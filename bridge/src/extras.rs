//! Pairing, the shared clipboard, looking for devices without being seen, the
//! connection check and backups.

use crate::engine::{Engine, Found, Internal, same};
use crate::files;
use crate::network::{introduction, protocol};
use crate::protocol::*;
use crate::settings::{Backup, DEFAULT_PORT, KnownDevice, Visibility};
use crate::texts;
use futures_util::StreamExt;
use localsend::discovery::{DeviceChannel, DiscoveredDevice, HttpChannel};
use localsend::http::client::v2::LsHttpClientV2;
use localsend::http::dto_v2::RegisterDtoV2;
use localsend::http::server::extension::ExtensionRequest;
use localsend::util::interface::{InterfaceFilter, local_interface_addresses};
use serde_json::{Value, json};
use std::collections::BTreeMap;
use std::io::ErrorKind;
use std::path::PathBuf;
use std::sync::Arc;
use std::time::{Duration, Instant, SystemTime};
use tokio::sync::mpsc;

/// What this app can do more than the original one.
const FEATURES: &[&str] = &["resume", "pair", "clipboard"];
const PAIRING_TIME: Duration = Duration::from_secs(5 * 60);
const MAX_CLIPBOARD: usize = 1024 * 1024;

/// The code on the screen of this device.
pub struct Showing {
    token: String,
    since: Instant,
    /// Wrong tokens so far.
    attempts: u32,
}

/// The contents of a pairing code.
#[derive(Debug, PartialEq)]
struct Code {
    hosts: Vec<String>,
    port: u16,
    fingerprint: String,
    token: String,
}

const CODE_START: &str = "localsend-native://pair?";

impl Code {
    fn text(&self) -> String {
        let Code {
            hosts,
            port,
            fingerprint,
            token,
        } = self;
        format!(
            "{CODE_START}h={}&p={port}&f={fingerprint}&t={token}",
            hosts.join(",")
        )
    }

    fn parse(text: &str) -> Option<Self> {
        let query = text
            .trim()
            .strip_prefix(CODE_START)?
            .replace("%2C", ",")
            .replace("%3A", ":");
        let values: BTreeMap<_, _> = query
            .split('&')
            .filter_map(|it| it.split_once('='))
            .collect();
        let fingerprint = values.get("f")?.to_ascii_uppercase();
        let valid = fingerprint.len() == 64 && fingerprint.bytes().all(|it| it.is_ascii_hexdigit());
        // Only addresses, so that a code cannot send requests to a website.
        let hosts: Vec<_> = values
            .get("h")?
            .split(',')
            .filter(|it| it.parse::<std::net::IpAddr>().is_ok())
            .collect();
        (valid && !hosts.is_empty()).then_some(Self {
            hosts: hosts.into_iter().map(str::to_string).collect(),
            port: values.get("p")?.parse().ok()?,
            fingerprint,
            token: values.get("t")?.to_string(),
        })
    }
}

impl Engine {
    /// The requests that only native apps send, see [`crate::receive`] too.
    pub fn extension_event(&mut self, request: ExtensionRequest) {
        let known = self.known(&request.fingerprint);
        let blocked = known.is_some_and(|it| it.blocked);
        // Dropping the request answers with 404, like an original app.
        if self.settings.compatibility || blocked {
            return;
        }
        let paired = known.is_some_and(|it| it.paired);
        let familiar = known.is_some_and(|it| it.favorite || it.paired);
        match request.path.as_str() {
            "hello" => {
                let visible = match self.visibility() {
                    Visibility::Everyone => true,
                    Visibility::Favorites => familiar,
                    Visibility::Hidden => false,
                };
                if visible {
                    let _ = request
                        .response_tx
                        .send((200, json!({ "features": FEATURES })));
                }
            }
            "pair" => self.pair_request(request),
            "clipboard" => {
                let Some(text) = request.body["text"].as_str() else {
                    return;
                };
                if !paired || !self.settings.share_clipboard || text.len() > MAX_CLIPBOARD {
                    return;
                }
                let device = known.map(crate::engine::offline);
                // So that it does not come back.
                self.clipboard = text.to_string();
                if let Some(device) = device {
                    let device = Device {
                        online: true,
                        ..device
                    };
                    self.emit(Event::Clipboard {
                        device,
                        text: text.to_string(),
                    });
                }
                let _ = request.response_tx.send((200, json!({})));
            }
            _ => self.resume_request(request),
        }
    }

    // MARK: Pairing

    pub fn show_pairing(&mut self, active: bool) {
        self.showing = None;
        if !active {
            return self.emit(Event::Pairing { code: None });
        }
        let encrypted = self.network.as_ref().filter(|it| it.encryption);
        let (Some(network), Some(identity), false) =
            (encrypted, &self.identity, self.settings.compatibility)
        else {
            let error = self.tr(
                "Pairing needs encryption, and the compatibility mode has to be off.",
                &[],
            );
            return self.emit(Event::Paired {
                device: None,
                error: Some(error),
            });
        };
        let token = uuid::Uuid::new_v4().simple().to_string();
        let mut hosts: Vec<_> = network
            .server
            .local_addresses()
            .iter()
            .map(|it| it.ip())
            .collect();
        // A shorter code is easier to scan.
        hosts.sort_by_key(|it| it.is_ipv6());
        hosts.truncate(3);
        let code = Code {
            hosts: hosts.iter().map(ToString::to_string).collect(),
            port: network.server.port(),
            fingerprint: identity.fingerprint.clone(),
            token: token.clone(),
        };
        self.emit(Event::Pairing {
            code: Some(code.text()),
        });
        self.showing = Some(Showing {
            token,
            since: Instant::now(),
            attempts: 0,
        });
    }

    pub fn expire_pairing(&mut self) {
        if self
            .showing
            .as_ref()
            .is_some_and(|it| it.since.elapsed() > PAIRING_TIME)
        {
            self.show_pairing(false);
        }
    }

    /// Another device scanned the code of this one.
    fn pair_request(&mut self, request: ExtensionRequest) {
        let Some(showing) = &mut self.showing else {
            return;
        };
        if request.body["token"].as_str() != Some(&showing.token) {
            showing.attempts += 1;
            if showing.attempts >= 5 {
                self.show_pairing(false);
            }
            return;
        }
        let address = Address {
            host: request.ip.to_string(),
            port: request.body["port"].as_u64().unwrap_or(0) as u16,
            https: true,
        };
        let device = partner(&request.body, request.fingerprint.clone(), address);
        let model = self.platform.as_ref().map(|it| it.name.clone());
        let answer = json!({ "alias": self.alias(), "model": model });
        let _ = request.response_tx.send((200, answer));
        self.show_pairing(false);
        self.paired(Ok(Box::new(device)));
    }

    /// Pairs with the device that shows `code`.
    pub fn pair(&self, code: &str) {
        let own = self
            .identity
            .as_ref()
            .map(|it| it.fingerprint.clone())
            .unwrap_or_default();
        let code = Code::parse(code).filter(|it| !same(&it.fingerprint, &own));
        let client = code
            .as_ref()
            .and_then(|it| self.client(Some(&it.fingerprint), Duration::from_secs(5)));
        let (Some(code), Some(client), Some(network)) = (code, client, &self.network) else {
            let error = self.tr("This is not a pairing code of another device.", &[]);
            return self.emit(Event::Paired {
                device: None,
                error: Some(error),
            });
        };
        let body = json!({
            "token": code.token,
            "alias": self.alias(),
            "model": self.platform.as_ref().map(|it| it.name.clone()),
            "port": network.server.port(),
        });
        let failed = self.tr("The other device did not answer. Check that it still shows the code and is on the same network.", &[]);
        let internal = self.internal.clone();
        tokio::spawn(async move {
            let mut device = Err(failed);
            for host in &code.hosts {
                let answer = client.extension(host, code.port, "/pair", &[], &body).await;
                if let Ok(answer) = answer {
                    let address = Address {
                        host: host.clone(),
                        port: code.port,
                        https: true,
                    };
                    device = Ok(Box::new(partner(&answer, code.fingerprint, address)));
                    break;
                }
            }
            let _ = internal.send(Internal::Paired { device }).await;
        });
    }

    pub fn paired(&mut self, device: Result<Box<KnownDevice>, String>) {
        let device = match device {
            Ok(device) => device,
            Err(error) => {
                return self.emit(Event::Paired {
                    device: None,
                    error: Some(error),
                });
            }
        };
        let mut known = self.known(&device.fingerprint).cloned().unwrap_or_default();
        known.fingerprint = device.fingerprint;
        known.alias = device.alias;
        known.model = device.model;
        known.kind = device.kind;
        known.address = device.address;
        known.blocked = false;
        known.favorite = true;
        known.paired = true;
        let device = crate::engine::offline(&known);
        let address = known.address.clone();
        self.set_device(known);
        self.emit(Event::Paired {
            device: Some(device),
            error: None,
        });
        // Lists it without waiting for the next search.
        if let (Some(address), Some(network)) = (address, &self.network)
            && self.visibility() == Visibility::Everyone
        {
            let discovery = network.discovery.clone();
            tokio::spawn(async move {
                let _ = discovery
                    .discover(&address.host, address.port, protocol(true))
                    .await;
            });
        }
    }

    // MARK: Clipboard

    pub fn share_clipboard(&mut self, text: String) {
        let sharing = self.settings.share_clipboard && !self.settings.compatibility;
        if !sharing || text.is_empty() || text.len() > MAX_CLIPBOARD || text == self.clipboard {
            return;
        }
        let online = self.devices.iter().filter(|it| it.online && it.paired);
        for device in online {
            let client = self.client(Some(&device.fingerprint), Duration::from_secs(5));
            let address = device.address.clone().filter(|it| it.https);
            if let (Some(client), Some(address)) = (client, address) {
                let body = json!({ "text": text });
                tokio::spawn(async move {
                    let Address { host, port, .. } = address;
                    let _ = client
                        .extension(&host, port, "/clipboard", &[], &body)
                        .await;
                });
            }
        }
        self.clipboard = text;
    }

    // MARK: Looking without being seen

    /// Finds devices with `info` instead of `register`, which would tell them
    /// the name of this one. The certificates prove who answers.
    pub fn looker(&self) -> Option<Looker> {
        let timeout = Duration::from_millis(self.settings.discovery_timeout.max(1000));
        let identity = self.identity.as_ref()?;
        let network = self.network.as_ref()?;
        let introduction = introduction(&network.config, identity, network.encryption);
        Some(Looker {
            certificate: identity.certificate.clone(),
            key: identity.key.clone(),
            own: identity.fingerprint.clone(),
            timeout,
            generation: self.generation,
            internal: self.internal.clone(),
            // Favorites may know that this device is there.
            introduction: (self.visibility() == Visibility::Favorites).then_some(introduction),
        })
    }

    pub fn search_unseen(&self, scan: bool) {
        let Some(looker) = self.looker() else { return };
        let mut targets: Vec<(String, u16, Option<String>)> = Vec::new();
        for known in self
            .known
            .iter()
            .filter(|it| (it.favorite || it.paired) && !it.blocked)
        {
            if let Some(address) = known.address.as_ref().filter(|it| it.https) {
                targets.push((
                    address.host.clone(),
                    address.port,
                    Some(known.fingerprint.clone()),
                ));
            }
        }
        for found in self.found.values() {
            if let Some(address) = found.device.channel.http() {
                targets.push((address.host.clone(), address.port, None));
            }
        }
        if scan {
            for own in local_interface_addresses(&InterfaceFilter::default()).unwrap_or_default() {
                let [a, b, c, last] = own.octets();
                let others = (1..=254).filter(|it| *it != last);
                targets.extend(others.map(|it| (format!("{a}.{b}.{c}.{it}"), DEFAULT_PORT, None)));
            }
        }
        tokio::spawn(async move {
            let started = SystemTime::now();
            let looker = Arc::new(looker);
            futures_util::stream::iter(targets)
                .for_each_concurrent(50, |(host, port, fingerprint)| {
                    let looker = looker.clone();
                    async move {
                        looker.look(&host, port, fingerprint).await;
                    }
                })
                .await;
            let ended = Internal::SearchEnded {
                generation: looker.generation,
                started,
            };
            let _ = looker.internal.send(ended).await;
        });
    }

    // MARK: Check

    pub fn check(&self, address: Option<Address>) {
        let mut findings = Vec::new();
        let mut add = |level, title: String, advice: String| {
            findings.push(Finding {
                level,
                title,
                advice,
            });
        };
        let tr = |text: &str, values: &[&str]| self.tr(text, values);
        match (&self.network, &self.error) {
            (Some(network), _) => {
                let port = network.server.port();
                add(
                    Level::Good,
                    tr("LocalSend is running on port {0}.", &[&port.to_string()]),
                    String::new(),
                );
                if port != DEFAULT_PORT {
                    add(
                        Level::Warning,
                        tr("LocalSend does not use the default port.", &[]),
                        tr(
                            "Some devices only look at port {0}. Change it in Settings > Network.",
                            &[&DEFAULT_PORT.to_string()],
                        ),
                    );
                }
                if network.server.local_addresses().is_empty() {
                    add(
                        Level::Problem,
                        tr("This computer is not connected to a network.", &[]),
                        tr(
                            "Connect to the same Wi-Fi network as the other device, or use a cable.",
                            &[],
                        ),
                    );
                }
                if network.discovery.multicast_error().is_some() {
                    add(
                        Level::Problem,
                        tr("Messages from other devices cannot be heard.", &[]),
                        tr(
                            "Check the firewall and quit other copies of LocalSend. Connecting to an address still works.",
                            &[],
                        ),
                    );
                }
                if !network.encryption {
                    add(
                        Level::Warning,
                        tr("Encryption is off.", &[]),
                        tr(
                            "Devices with encryption may not find this one. Turn it on in Settings > Network.",
                            &[],
                        ),
                    );
                }
            }
            (None, Some((error, in_use))) => {
                let advice = match in_use {
                    true => tr(
                        "Another program uses the port, often another copy of LocalSend. Quit it or choose another port.",
                        &[],
                    ),
                    false => error.clone(),
                };
                add(Level::Problem, tr("LocalSend is not running.", &[]), advice);
            }
            (None, None) => add(
                Level::Problem,
                tr("LocalSend is not running.", &[]),
                String::new(),
            ),
        }
        if self.visibility() != Visibility::Everyone {
            add(
                Level::Warning,
                tr("Not everyone can see this device.", &[]),
                tr(
                    "Other devices only find it when the visibility is set to Everyone.",
                    &[],
                ),
            );
        }
        let online = self.devices.iter().filter(|it| it.online).count();
        if online > 0 {
            add(
                Level::Good,
                tr("Devices that answer: {0}", &[&online.to_string()]),
                String::new(),
            );
        } else {
            add(
                Level::Warning,
                tr("No device answers.", &[]),
                tr(
                    "Open LocalSend on the other device. Guest networks and routers with AP isolation keep devices apart, and so can a VPN.",
                    &[],
                ),
            );
        }
        let Some(address) = address else {
            return self.emit(Event::Checked { findings });
        };
        let language = self.language().to_string();
        let mac = self.platform.as_ref().is_some_and(|it| it.name == "macOS");
        let client = self.client(None, Duration::from_secs(4));
        let emit = self.emitter();
        tokio::spawn(async move {
            findings.push(check_address(&address, client, &language, mac).await);
            emit(Event::Checked { findings });
        });
    }

    // MARK: Backup

    pub fn backup(&self, path: PathBuf, app: Value) {
        // Settings of the other platform survive a round trip through this one.
        let mut apps = BTreeMap::new();
        if let Some(platform) = &self.platform {
            apps.insert(platform.name.clone(), app);
        }
        let backup = Backup {
            localsend_backup: 1,
            settings: self.settings.clone(),
            devices: self.known.clone(),
            apps,
        };
        let result = serde_json::to_vec_pretty(&backup)
            .map_err(std::io::Error::from)
            .and_then(|text| std::fs::write(path, text));
        self.emit(Event::BackedUp {
            error: result.err().map(|it| it.to_string()),
        });
    }

    pub fn restore(&mut self, path: PathBuf) {
        let backup = std::fs::read(path)
            .ok()
            .and_then(|text| serde_json::from_slice::<Backup>(&text).ok())
            .filter(|it| it.localsend_backup == 1);
        let Some(backup) = backup else {
            let error = self.tr("This file is not a backup of LocalSend.", &[]);
            return self.emit(Event::Restored {
                app: None,
                error: Some(error),
            });
        };
        let own = self
            .identity
            .as_ref()
            .map(|it| it.fingerprint.clone())
            .unwrap_or_default();
        self.known = backup
            .devices
            .into_iter()
            .filter(|it| !same(&it.fingerprint, &own))
            .collect();
        self.known_changed();
        self.change_settings(backup.settings, true);
        self.report_devices();
        let platform = self
            .platform
            .as_ref()
            .map(|it| it.name.as_str())
            .unwrap_or_default();
        let app = backup.apps.get(platform).cloned();
        self.emit(Event::Restored { app, error: None });
    }
}

/// The other side of a pairing, from what it says about itself.
fn partner(body: &Value, fingerprint: String, address: Address) -> KnownDevice {
    let text = |key: &str| {
        body[key]
            .as_str()
            .map(files::printable)
            .filter(|it| !it.is_empty())
    };
    KnownDevice {
        fingerprint,
        alias: text("alias").unwrap_or_else(|| address.host.clone()),
        model: text("model"),
        kind: "desktop".to_string(),
        address: Some(address),
        ..KnownDevice::default()
    }
}

pub struct Looker {
    certificate: String,
    key: String,
    own: String,
    timeout: Duration,
    generation: u64,
    internal: mpsc::Sender<Internal>,
    introduction: Option<RegisterDtoV2>,
}

impl Looker {
    fn client(&self, fingerprint: Option<String>) -> Option<LsHttpClientV2> {
        LsHttpClientV2::try_new(
            &self.key,
            &self.certificate,
            fingerprint,
            Some(self.timeout),
        )
        .ok()
    }

    /// Returns whether a device answered.
    pub async fn look(&self, host: &str, port: u16, fingerprint: Option<String>) -> bool {
        let favorite = fingerprint.is_some();
        let fingerprint = match fingerprint {
            Some(fingerprint) => fingerprint,
            None => {
                let Some(client) = self.client(None) else {
                    return false;
                };
                let Ok(info) = client.info(protocol(true), host, port).await else {
                    return false;
                };
                info.fingerprint
            }
        }
        .to_ascii_uppercase();
        if same(&fingerprint, &self.own) {
            return false;
        }
        // The certificate has to match what the device says.
        let Some(client) = self.client(Some(fingerprint.clone())) else {
            return false;
        };
        let Ok(info) = client.info(protocol(true), host, port).await else {
            return false;
        };
        if let (true, Some(introduction)) = (favorite, &self.introduction) {
            let _ = client
                .register(protocol(true), host, port, introduction.clone())
                .await;
        }
        let device = DiscoveredDevice {
            alias: info.alias,
            version: info.version,
            device_model: info.device_model,
            device_type: info.device_type,
            fingerprint,
            channel: DeviceChannel::Http(HttpChannel {
                host: host.to_string(),
                port,
                protocol: protocol(true),
            }),
            download: info.download,
        };
        let found = Box::new(Found {
            device,
            seen: SystemTime::now(),
        });
        let generation = self.generation;
        self.internal
            .send(Internal::Found { generation, found })
            .await
            .is_ok()
    }
}

/// Finds out what keeps an address from answering.
async fn check_address(
    address: &Address,
    client: Option<LsHttpClientV2>,
    language: &str,
    mac: bool,
) -> Finding {
    let Address { host, port, .. } = address;
    let tr = |text: &str| texts::tr(language, text, &[host, &port.to_string()]);
    let problem = |title: &str, advice: &str| Finding {
        level: Level::Problem,
        title: tr(title),
        advice: tr(advice),
    };
    let target = if host.contains(':') {
        format!("[{host}]:{port}")
    } else {
        format!("{host}:{port}")
    };
    let connecting = tokio::net::TcpStream::connect(target);
    let error = match tokio::time::timeout(Duration::from_secs(4), connecting).await {
        Ok(Ok(_)) => {
            if let Some(client) = client {
                for https in [true, false] {
                    if let Ok(info) = client.info(protocol(https), host, *port).await {
                        let name = files::printable(&info.alias);
                        return Finding {
                            level: Level::Good,
                            title: texts::tr(language, "{0} answers at {1}.", &[&name, host]),
                            advice: String::new(),
                        };
                    }
                }
            }
            return problem(
                "Something else answers at {0}.",
                "The device does not want to be seen, or another program uses port {1}.",
            );
        }
        Ok(Err(error)) => error.kind(),
        Err(_) => ErrorKind::TimedOut,
    };
    match error {
        ErrorKind::ConnectionRefused => problem(
            "{0} is there, but LocalSend is not open.",
            "Open LocalSend on that device, and check that it uses port {1}.",
        ),
        ErrorKind::HostUnreachable | ErrorKind::NetworkUnreachable if mac => problem(
            "{0} cannot be reached.",
            "Check the address, and allow LocalSend in System Settings > Privacy & Security > Local Network.",
        ),
        ErrorKind::HostUnreachable | ErrorKind::NetworkUnreachable => problem(
            "{0} cannot be reached.",
            "Check the address, and that both devices are on the same network.",
        ),
        _ => problem(
            "{0} does not answer.",
            "A firewall on that device or AP isolation on the router blocks the connection, or the address is wrong.",
        ),
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn pairing_codes_survive_a_round_trip() {
        let code = Code {
            hosts: vec!["192.168.1.2".to_string(), "fd00::1".to_string()],
            port: 53317,
            fingerprint: "AB".repeat(32),
            token: "secret".to_string(),
        };
        assert_eq!(Code::parse(&code.text()), Some(code));
        let website = format!("{CODE_START}h=example.org&p=1&f={}&t=a", "AB".repeat(32));
        assert_eq!(Code::parse(&website), None);
        assert_eq!(Code::parse("https://localsend.org"), None);
    }
}
