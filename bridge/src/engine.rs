//! The single task that owns all state. Everything reaches it as a message, so
//! nothing here needs a lock. The parts are in their own files: [`crate::receive`],
//! [`crate::outgoing`] and [`crate::extras`].

use crate::extras::Showing;
use crate::files::{self, Source};
use crate::identity::Identity;
use crate::limiter::Limiter;
use crate::network::{self, Config, Network};
use crate::protocol::*;
use crate::receive::{Pending, Receiving, SaveError};
use crate::send::{Sending, Sent};
use crate::settings::*;
use crate::texts;
use localsend::discovery::{
    ChannelState, DeviceChannel, DiscoveredDevice, DiscoveryEvent, HttpChannel, Outbound,
    StatefulDevice,
};
use localsend::http::client::v2::LsHttpClientV2;
use localsend::http::dto_v2::RegisterDtoV2;
use localsend::http::server::extension::{ExtensionConfig, ExtensionRequest};
use localsend::http::server::v2::ServerEventV2;
use localsend::http::server::web::{WebDownloadConfig, WebDownloadEvent, WebMode};
use localsend::model::discovery::{DeviceType, ProtocolType};
use localsend::model::transfer::FileDto;
use localsend::util::interface::{InterfaceFilter, local_interface_addresses};
use std::collections::{HashMap, HashSet};
use std::path::PathBuf;
use std::sync::{Arc, RwLock};
use std::time::{Duration, Instant, SystemTime};
use tokio::sync::{mpsc, oneshot};

pub type Emit = Arc<dyn Fn(Event) + Send + Sync>;

const HISTORY_LIMIT: usize = 2000;

/// A device found without telling it who is looking.
#[derive(Clone)]
pub struct Found {
    pub device: DiscoveredDevice,
    pub seen: SystemTime,
}

/// What the background tasks report back.
pub enum Internal {
    Dialed {
        fingerprint: String,
        channel: DeviceChannel,
        result: Result<(), String>,
    },
    SendStarted {
        id: String,
        session: String,
    },
    Sent(Sent),
    SendEnded {
        id: String,
        state: TransferState,
        error: Option<String>,
        retry: bool,
    },
    /// Where a device is now, for a transfer that lost it.
    Locate {
        fingerprint: String,
        reply: oneshot::Sender<Option<(Address, DeviceChannel)>>,
    },
    Convert {
        id: String,
        path: PathBuf,
        reply: oneshot::Sender<Option<PathBuf>>,
    },
    Received {
        session: String,
        file: String,
        result: Result<PathBuf, SaveError>,
    },
    SearchEnded {
        generation: u64,
        started: SystemTime,
    },
    Found {
        generation: u64,
        found: Box<Found>,
    },
    LinkFiles {
        files: files::Collection,
        pin: Option<String>,
        encryption: bool,
    },
    Paired {
        device: Result<Box<KnownDevice>, String>,
    },
    Watched {
        folder: PathBuf,
        files: Seen,
    },
}

struct Link {
    kind: LinkKind,
    encryption: bool,
    pin: Option<String>,
    files: HashMap<String, FileDto>,
    sources: HashMap<String, Source>,
}

/// Read by the server to decide who sees this device.
#[derive(Default)]
struct Audience {
    visibility: Visibility,
    favorites: HashSet<String>,
    blocked: HashSet<String>,
    /// Browsers have no certificate.
    link: bool,
}

impl Audience {
    fn includes(&self, fingerprint: Option<&str>) -> bool {
        match fingerprint.map(str::to_ascii_uppercase) {
            Some(it) if self.blocked.contains(&it) => false,
            None if self.link => true,
            Some(it) if self.favorites.contains(&it) => self.visibility != Visibility::Hidden,
            _ => self.visibility == Visibility::Everyone,
        }
    }
}

pub struct Engine {
    emit: Emit,
    pub platform: Option<Platform>,
    pub settings: Settings,
    pub known: Vec<KnownDevice>,
    pub history: Vec<HistoryEntry>,
    pub statistics: Statistics,
    pub queue: Vec<Queued>,
    pub watched: Watched,
    /// The files of the previous look at the watched folder.
    pub candidates: Seen,
    pub watching: bool,
    /// Saved and reported together, because a transfer can change them often.
    pub history_changed: bool,
    pub statistics_changed: bool,
    pub identity: Option<Identity>,
    pub network: Option<Network>,
    configured: Option<Config>,
    pub place: Option<NetworkName>,
    reported_visibility: Option<(Visibility, Option<NetworkName>)>,
    audience: Arc<RwLock<Audience>>,
    /// Why the network is down.
    pub error: Option<(String, bool)>,
    link: Option<Link>,
    /// The network restarts once nothing is being received.
    pub restart: bool,
    pub pending: Option<Pending>,
    pub receiving: Option<Receiving>,
    /// Transfers that can continue when the sender is back.
    pub interrupted: Vec<(Receiving, Instant)>,
    pub sending: HashMap<String, Sending>,
    /// When a device may be tried again for the queue, by fingerprint.
    pub retries: HashMap<String, Instant>,
    pub limiter: Arc<Limiter>,
    pub conversions: HashMap<String, oneshot::Sender<Option<PathBuf>>>,
    pub showing: Option<Showing>,
    pub clipboard: String,
    downloads: HashMap<String, oneshot::Sender<bool>>,
    /// Counts network starts, so that results of an old one are recognized.
    pub generation: u64,
    searching: bool,
    /// Devices that did not answer since then are hidden.
    seen_after: Option<SystemTime>,
    pub found: HashMap<String, Found>,
    pub devices: Vec<Device>,
    server_events: mpsc::Sender<ServerEventV2>,
    discovery_events: mpsc::Sender<DiscoveryEvent>,
    web_events: mpsc::Sender<WebDownloadEvent>,
    extension_events: mpsc::Sender<ExtensionRequest>,
    pub internal: mpsc::Sender<Internal>,
}

/// Runs until every command sender is gone.
pub async fn run(mut commands: mpsc::UnboundedReceiver<Command>, emit: Emit) {
    let (server_events, mut server_rx) = mpsc::channel(64);
    let (discovery_events, mut discovery_rx) = mpsc::channel(64);
    let (web_events, mut web_rx) = mpsc::channel(16);
    let (extension_events, mut extension_rx) = mpsc::channel(16);
    let (internal, mut internal_rx) = mpsc::channel(256);
    let mut engine = Engine {
        emit,
        platform: None,
        settings: Settings::default(),
        known: Vec::new(),
        history: Vec::new(),
        statistics: Statistics::default(),
        queue: Vec::new(),
        watched: Watched::default(),
        candidates: Seen::new(),
        watching: false,
        history_changed: false,
        statistics_changed: false,
        identity: None,
        network: None,
        configured: None,
        place: None,
        reported_visibility: None,
        audience: Arc::default(),
        error: None,
        link: None,
        restart: false,
        pending: None,
        receiving: None,
        interrupted: Vec::new(),
        sending: HashMap::new(),
        retries: HashMap::new(),
        limiter: Arc::default(),
        conversions: HashMap::new(),
        showing: None,
        clipboard: String::new(),
        downloads: HashMap::new(),
        generation: 0,
        searching: false,
        seen_after: None,
        found: HashMap::new(),
        devices: Vec::new(),
        server_events,
        discovery_events,
        web_events,
        extension_events,
        internal,
    };
    let interval = |milliseconds| {
        let mut interval = tokio::time::interval(Duration::from_millis(milliseconds));
        interval.set_missed_tick_behavior(tokio::time::MissedTickBehavior::Skip);
        interval
    };
    let (mut tick, mut slow_tick) = (interval(100), interval(1000));
    loop {
        tokio::select! {
            command = commands.recv() => match command {
                Some(command) => engine.command(command).await,
                None => break,
            },
            Some(event) = server_rx.recv() => engine.server_event(event).await,
            Some(event) = discovery_rx.recv() => engine.discovery_event(event),
            Some(event) = web_rx.recv() => engine.web_event(event),
            Some(event) = extension_rx.recv() => engine.extension_event(event),
            Some(event) = internal_rx.recv() => engine.internal_event(event),
            _ = tick.tick(), if engine.transferring() => engine.report_progress(),
            _ = slow_tick.tick() => engine.every_second(),
        }
        engine.restart_if_idle().await;
    }
    for sending in engine.sending.values() {
        sending.cancel.cancel();
    }
    engine.save_changes();
    if let Some(network) = engine.network.take() {
        network.stop().await;
    }
}

/// Fingerprints are hexadecimal, and some devices write them in lowercase.
pub fn same(first: &str, second: &str) -> bool {
    !first.is_empty() && first.eq_ignore_ascii_case(second)
}

pub fn now() -> u64 {
    SystemTime::UNIX_EPOCH
        .elapsed()
        .map_or(0, |it| it.as_millis() as u64)
}

impl Engine {
    pub fn emit(&self, event: Event) {
        (self.emit)(event);
    }

    pub fn emitter(&self) -> Emit {
        self.emit.clone()
    }

    pub fn language(&self) -> &str {
        self.platform.as_ref().map_or("en", |it| &it.language)
    }

    pub fn tr(&self, text: &str, values: &[&str]) -> String {
        texts::tr(self.language(), text, values)
    }

    pub fn alias(&self) -> String {
        self.settings.alias(
            self.platform
                .as_ref()
                .map_or("LocalSend", |it| &it.computer_name),
        )
    }

    pub fn save<T: serde::Serialize>(&self, name: &str, value: &T) {
        if let Some(platform) = &self.platform
            && let Err(error) = save(&platform.data_folder, name, value)
        {
            self.emit(Event::Notice {
                text: self.tr(
                    "The settings could not be saved. {0}",
                    &[&error.to_string()],
                ),
            });
        }
    }

    fn transferring(&self) -> bool {
        self.receiving.is_some() || !self.sending.is_empty()
    }

    async fn command(&mut self, command: Command) {
        match command {
            Command::Start { platform } => self.start(platform),
            Command::Settings { settings } => self.change_settings(settings, false),
            Command::RandomName => {
                let mut settings = self.settings.clone();
                settings.random_name = random_name(&settings.random_name);
                self.change_settings(settings, true);
            }
            Command::SetDevice { device } => self.set_device(device),
            Command::Network { network } => {
                self.place = network;
                self.update_audience();
            }
            Command::Restart => {
                self.restart = true;
                self.pause_receiving();
            }
            Command::Refresh { scan } => self.search(scan),
            Command::Probe { address } => self.probe(address),
            Command::Answer { id, files } => self.answer(&id, files),
            Command::AnswerDownload { id, accept } => {
                if let Some(decision) = self.downloads.remove(&id) {
                    let _ = decision.send(accept);
                }
            }
            Command::Send {
                id,
                fingerprint,
                items,
            } => self.send(id, &fingerprint, items),
            Command::Pin { id, pin } => {
                if let Some(sending) = self.sending.get(&id) {
                    let _ = sending.pins.send(pin);
                }
            }
            Command::Cancel { id } => self.cancel(&id),
            Command::Converted { id, path } => {
                if let Some(reply) = self.conversions.remove(&id) {
                    let _ = reply.send(path);
                }
            }
            Command::ShareLink {
                items,
                pin,
                encryption,
            } => {
                // Listing a large folder must not block the engine.
                let internal = self.internal.clone();
                tokio::spawn(async move {
                    if let Ok(files) =
                        tokio::task::spawn_blocking(move || files::collect(&items)).await
                    {
                        let _ = internal
                            .send(Internal::LinkFiles {
                                files,
                                pin,
                                encryption,
                            })
                            .await;
                    }
                });
            }
            Command::ReceiveLink { encryption } => {
                self.link = Some(Link {
                    kind: LinkKind::Receive,
                    encryption,
                    pin: None,
                    files: HashMap::new(),
                    sources: HashMap::new(),
                });
                self.restart = true;
                self.update_audience();
            }
            Command::StopLink => {
                self.restart |= self.link.take().is_some();
                self.downloads.clear();
                self.update_audience();
            }
            Command::ShowPairing { active } => self.show_pairing(active),
            Command::Pair { code } => self.pair(&code),
            Command::Clipboard { text } => self.share_clipboard(text),
            Command::RemoveHistory { ids } => {
                self.history.retain(|entry| !ids.contains(&entry.id));
                self.history_changed = true;
                self.save_changes();
            }
            Command::ClearHistory => {
                self.history.clear();
                self.history_changed = true;
                self.save_changes();
            }
            Command::ResetStatistics => {
                self.statistics = Statistics::default();
                self.statistics_changed = true;
                self.save_changes();
            }
            Command::Backup { path, app } => self.backup(path, app),
            Command::Restore { path } => self.restore(path),
            Command::Check { address } => self.check(address),
        }
    }

    fn every_second(&mut self) {
        self.save_changes();
        self.expire_interrupted();
        self.expire_pairing();
        self.look_at_watched_folder();
        self.send_queued();
    }

    pub fn save_changes(&mut self) {
        if std::mem::take(&mut self.history_changed) {
            self.save("history.json", &self.history);
            self.emit(Event::History {
                entries: self.history.clone(),
            });
        }
        if std::mem::take(&mut self.statistics_changed) {
            self.save("statistics.json", &self.statistics);
            self.emit(Event::Statistics {
                statistics: self.statistics.clone(),
            });
        }
    }

    // MARK: Settings

    fn start(&mut self, platform: Platform) {
        let first = self.platform.is_none();
        if first {
            let folder = &platform.data_folder;
            self.settings = load(folder, "settings.json");
            self.settings.repair();
            self.known = load(folder, "devices.json");
            self.history = load(folder, "history.json");
            self.statistics = load(folder, "statistics.json");
            self.queue = load(folder, "queue.json");
            self.watched = load(folder, "watched.json");
        }
        self.platform = Some(platform);
        if first {
            self.limiter.set(self.settings.speed_limit);
            self.emit(Event::Settings {
                settings: self.settings.clone(),
            });
            self.emit(Event::KnownDevices {
                devices: self.known.clone(),
            });
            self.emit(Event::History {
                entries: self.history.clone(),
            });
            self.emit(Event::Statistics {
                statistics: self.statistics.clone(),
            });
            self.report_queue();
            self.remove_old_parts();
            self.restart = true;
        }
        self.update_audience();
        self.restart |= self.configured.as_ref() != Some(&self.config());
    }

    /// `report` tells the app, which knows about its own changes.
    pub fn change_settings(&mut self, mut settings: Settings, report: bool) {
        settings.repair();
        let report = report || settings.random_name != self.settings.random_name;
        self.settings = settings;
        self.save("settings.json", &self.settings);
        self.limiter.set(self.settings.speed_limit);
        self.update_audience();
        self.restart |= self.configured.as_ref() != Some(&self.config());
        if report {
            self.emit(Event::Settings {
                settings: self.settings.clone(),
            });
        }
    }

    fn config(&self) -> Config {
        Config {
            alias: self.alias(),
            model: self
                .platform
                .as_ref()
                .map_or(String::new(), |it| it.name.clone()),
            port: self.settings.port,
            encryption: self
                .link
                .as_ref()
                .map_or(self.settings.encryption, |it| it.encryption),
            pin: self.settings.active_pin(),
            verify_checksums: self.settings.verify_checksums,
            discovery_timeout: self.settings.discovery_timeout,
        }
    }

    pub fn visibility(&self) -> Visibility {
        let Some(place) = &self.place else {
            return self.settings.visibility;
        };
        let rule = self
            .settings
            .network_rules
            .iter()
            .find(|rule| rule.id == place.id);
        match (rule, self.settings.new_networks) {
            (Some(rule), _) => rule.visibility,
            (None, Some(visibility)) => visibility,
            (None, None) => self.settings.visibility,
        }
    }

    /// Applies who may see this device.
    pub fn update_audience(&mut self) {
        let visibility = self.visibility();
        let select = |test: fn(&KnownDevice) -> bool| {
            self.known
                .iter()
                .filter(|it| test(it))
                .map(|it| it.fingerprint.to_ascii_uppercase())
                .collect()
        };
        *self.audience.write().unwrap() = Audience {
            visibility,
            favorites: select(|it| it.favorite || it.paired),
            blocked: select(|it| it.blocked),
            link: self.link.is_some(),
        };
        let current = (visibility, self.place.clone());
        if self.reported_visibility.as_ref() == Some(&current) {
            return;
        }
        let before = self.reported_visibility.replace(current).map(|it| it.0);
        self.emit(Event::Visibility {
            visibility,
            network: self.place.clone(),
        });
        if let Some(network) = &self.network {
            network
                .discovery
                .set_answer_announcements(visibility == Visibility::Everyone);
        }
        if before.is_some_and(|before| before != visibility) {
            self.searching = false;
            self.search(true);
        }
    }

    // MARK: Known devices

    pub fn known(&self, fingerprint: &str) -> Option<&KnownDevice> {
        self.known
            .iter()
            .find(|it| same(&it.fingerprint, fingerprint))
    }

    pub fn set_device(&mut self, mut device: KnownDevice) {
        if device.fingerprint.is_empty() {
            return;
        }
        // One of them has to win.
        if device.blocked {
            device.favorite = false;
            device.paired = false;
        }
        self.known
            .retain(|it| !same(&it.fingerprint, &device.fingerprint));
        if !device.is_empty() {
            self.known.push(device);
        }
        self.known_changed();
        self.update_audience();
        self.report_devices();
    }

    pub fn known_changed(&self) {
        self.save("devices.json", &self.known);
        self.emit(Event::KnownDevices {
            devices: self.known.clone(),
        });
    }

    /// A device whose identity is certain gets the names that the user gave it.
    pub fn describe(&self, device: &DiscoveredDevice, address: Address) -> Device {
        let known = self.known(&device.fingerprint);
        let alias = files::printable(&device.alias);
        Device {
            fingerprint: device.fingerprint.clone(),
            name: known
                .map(|it| it.nickname.trim())
                .filter(|it| !it.is_empty())
                .unwrap_or(&alias)
                .to_string(),
            alias,
            model: device.device_model.as_deref().map(files::printable),
            kind: kind(&device.device_type),
            icon: known.map(|it| it.icon.clone()).unwrap_or_default(),
            address: Some(address),
            favorite: known.is_some_and(|it| it.favorite),
            paired: known.is_some_and(|it| it.paired),
            online: true,
        }
    }

    // MARK: Network

    async fn restart_if_idle(&mut self) {
        if !self.restart || self.receiving.is_some() || self.pending.is_some() {
            return;
        }
        self.restart = false;
        let Some(folder) = self.platform.as_ref().map(|it| it.data_folder.clone()) else {
            return;
        };

        // The devices are gone with the discovery, so look for them again.
        let mut channels = Vec::new();
        if let Some(network) = self.network.take() {
            channels.extend(
                network
                    .discovery
                    .devices()
                    .iter()
                    .filter_map(|device| device.get_best_channel()?.http().cloned()),
            );
            network.stop().await;
        }
        self.generation += 1;
        self.seen_after = None;
        self.searching = false;

        let identity = match &self.identity {
            Some(identity) => identity.clone(),
            None => match Identity::load(&folder) {
                Ok(identity) => self.identity.insert(identity).clone(),
                Err(error) => {
                    self.error = Some((format!("{error:#}"), false));
                    return self.report_status();
                }
            },
        };
        let config = self.config();
        let web = match &self.link {
            None => WebMode::Disabled,
            Some(Link {
                kind: LinkKind::Receive,
                ..
            }) => WebMode::Upload,
            Some(link) => WebMode::Download(WebDownloadConfig {
                files: link.files.clone(),
                pin: link.pin.clone(),
                event_tx: self.web_events.clone(),
            }),
        };
        let audience = self.audience.clone();
        let started = Network::start(
            &config,
            &identity,
            web,
            config.encryption,
            ExtensionConfig {
                request_tx: self.extension_events.clone(),
                visibility: Arc::new(move |it| audience.read().unwrap().includes(it)),
            },
            self.server_events.clone(),
            self.discovery_events.clone(),
        )
        .await;
        self.configured = Some(config);
        match started {
            Ok(network) => {
                let answer = self.visibility() == Visibility::Everyone;
                network.discovery.set_answer_announcements(answer);
                self.error = None;
                self.network = Some(network);
            }
            Err(error) => {
                let in_use = error
                    .downcast_ref::<std::io::Error>()
                    .is_some_and(|error| error.kind() == std::io::ErrorKind::AddrInUse);
                self.error = Some((format!("{error:#}"), in_use));
            }
        }
        self.report_status();
        self.report_devices();
        channels.extend(self.known_channels());
        self.search_channels(channels, true);
    }

    fn known_channels(&self) -> impl Iterator<Item = HttpChannel> {
        let wanted = |it: &&KnownDevice| (it.favorite || it.paired) && !it.blocked;
        self.known
            .iter()
            .filter(wanted)
            .filter_map(|it| it.address.as_ref().map(HttpChannel::from))
    }

    pub fn report_status(&self) {
        let mut status = (self.settings.port, Vec::new(), Vec::new());
        let mut encryption = self.settings.encryption;
        let mut multicast = false;
        if let Some(network) = &self.network {
            let scheme = if network.encryption { "https" } else { "http" };
            status.0 = network.server.port();
            // A URL with an IPv4 address is easier to read and to type.
            let mut addresses = network.server.local_addresses();
            addresses.sort_by_key(|address| address.is_ipv6());
            status.1 = addresses
                .iter()
                .map(|address| address.ip().to_string())
                .collect();
            if self.link.is_some() {
                status.2 = addresses
                    .iter()
                    .map(|it| format!("{scheme}://{it}"))
                    .collect();
            }
            encryption = network.encryption;
            multicast = network.discovery.multicast_error().is_none();
        }
        self.emit(Event::Status {
            port: status.0,
            fingerprint: self
                .identity
                .as_ref()
                .map(|it| it.fingerprint.clone())
                .unwrap_or_default(),
            addresses: status.1,
            encryption,
            link: self
                .network
                .as_ref()
                .and(self.link.as_ref())
                .map(|link| link.kind),
            links: status.2,
            error: self.error.as_ref().map(|error| error.0.clone()),
            port_in_use: self.error.as_ref().is_some_and(|error| error.1),
            multicast,
        });
    }

    // MARK: Devices

    fn search(&mut self, scan: bool) {
        let mut channels: Vec<HttpChannel> = self.known_channels().collect();
        if let Some(network) = &self.network {
            for device in network.discovery.devices() {
                channels.extend(device.channels.keys().filter_map(|it| it.http().cloned()));
            }
        }
        self.search_channels(channels, scan);
    }

    fn search_channels(&mut self, channels: Vec<HttpChannel>, scan: bool) {
        let (Some(network), false) = (&self.network, self.searching) else {
            return;
        };
        self.searching = true;
        self.emit(Event::Searching { active: true });
        let internal = self.internal.clone();
        let generation = self.generation;
        if self.visibility() != Visibility::Everyone {
            return self.search_unseen(scan);
        }
        let discovery = network.discovery.clone();
        let channels: Vec<_> = channels
            .into_iter()
            .collect::<HashSet<_>>()
            .into_iter()
            .collect();
        tokio::spawn(async move {
            let started = SystemTime::now();
            if scan {
                let interfaces =
                    local_interface_addresses(&InterfaceFilter::default()).unwrap_or_default();
                // Other devices keep the default port when this one changes it.
                let _ = discovery
                    .discover_staged(
                        channels,
                        interfaces,
                        DEFAULT_PORT,
                        ProtocolType::Https,
                        Duration::from_secs(1),
                    )
                    .await;
            } else {
                let _ = tokio::join!(
                    discovery.announce(),
                    discovery.discover_known_http_channels(channels)
                );
            }
            let _ = internal
                .send(Internal::SearchEnded {
                    generation,
                    started,
                })
                .await;
        });
    }

    fn probe(&self, address: Address) {
        let Some(network) = &self.network else {
            return self.emit(Event::Probed {
                host: address.host,
                found: false,
            });
        };
        let emit = self.emit.clone();
        if self.visibility() != Visibility::Everyone {
            let looker = self.looker();
            tokio::spawn(async move {
                let found = match looker {
                    Some(looker) => looker.look(&address.host, address.port, None).await,
                    None => false,
                };
                emit(Event::Probed {
                    host: address.host,
                    found,
                });
            });
            return;
        }
        let discovery = network.discovery.clone();
        tokio::spawn(async move {
            // A device without encryption only answers to plain HTTP.
            for https in [address.https, !address.https] {
                let protocol = network::protocol(https);
                if let Ok(Some(_)) = discovery
                    .discover(&address.host, address.port, protocol)
                    .await
                {
                    return emit(Event::Probed {
                        host: address.host,
                        found: true,
                    });
                }
            }
            emit(Event::Probed {
                host: address.host,
                found: false,
            });
        });
    }

    fn discovery_event(&mut self, event: DiscoveryEvent) {
        match event {
            DiscoveryEvent::Discovered { .. } | DiscoveryEvent::Updated { .. } => {
                self.report_devices();
            }
            DiscoveryEvent::Unreachable { .. } => {}
            DiscoveryEvent::MulticastFailed => self.restart = true,
        }
    }

    pub fn report_devices(&mut self) {
        let mut devices: Vec<Device> = Vec::new();
        if let Some(network) = &self.network {
            devices.extend(
                network
                    .discovery
                    .devices()
                    .iter()
                    .filter(|device| self.seen_after.is_none_or(|time| last_seen(device) >= time))
                    .filter_map(|device| {
                        let address = device.get_best_channel()?.http()?;
                        Some(self.describe(&device.device, address.into()))
                    }),
            );
        }
        for found in self.found.values() {
            let recent = found
                .seen
                .elapsed()
                .is_ok_and(|it| it < Duration::from_secs(90));
            if recent
                && !devices
                    .iter()
                    .any(|it| same(&it.fingerprint, &found.device.fingerprint))
                && let Some(address) = found.device.channel.http()
            {
                devices.push(self.describe(&found.device, address.into()));
            }
        }
        self.follow(&devices);
        devices.retain(|it| !self.known(&it.fingerprint).is_some_and(|it| it.blocked));
        for known in &self.known {
            let listed = devices
                .iter()
                .any(|it| same(&it.fingerprint, &known.fingerprint));
            if !listed && !known.blocked && (known.favorite || known.paired) {
                devices.push(offline(known));
            }
        }
        // A device keeps its place, also when it goes away or another one comes:
        // a list that moves under a click would send files to the wrong device.
        devices.sort_by_cached_key(|it| {
            let place = |old: &Device| same(&old.fingerprint, &it.fingerprint);
            (
                !(it.favorite || it.paired),
                self.devices.iter().position(place).unwrap_or(usize::MAX),
                it.name.to_lowercase(),
                it.fingerprint.clone(),
            )
        });
        if devices != self.devices || self.generation == 1 {
            self.devices = devices.clone();
            self.emit(Event::Devices { devices });
        }
        self.send_queued();
    }

    /// Remembers the new name or address of known devices.
    fn follow(&mut self, devices: &[Device]) {
        let mut changed = false;
        for device in devices {
            let Some(known) = self
                .known
                .iter_mut()
                .find(|it| same(&it.fingerprint, &device.fingerprint))
            else {
                continue;
            };
            let before = known.clone();
            known.alias.clone_from(&device.alias);
            known.model.clone_from(&device.model);
            known.kind.clone_from(&device.kind);
            known.address.clone_from(&device.address);
            changed |= *known != before;
        }
        if changed {
            self.known_changed();
        }
    }

    /// How a device can be reached now.
    pub fn target(&self, fingerprint: &str) -> Option<(Device, DeviceChannel)> {
        let network = self.network.as_ref()?;
        let stored = network
            .discovery
            .device_by_fingerprint(fingerprint)
            .and_then(|device| Some((device.device.clone(), device.get_best_channel()?.clone())));
        let (device, channel) = stored.or_else(|| {
            let found = &self.found.get(&fingerprint.to_ascii_uppercase())?.device;
            Some((found.clone(), found.channel.clone()))
        })?;
        let address = Address::from(channel.http()?);
        Some((self.describe(&device, address), channel))
    }

    /// A client for short requests to a device. `None` accepts any device.
    pub fn client(&self, fingerprint: Option<&str>, timeout: Duration) -> Option<LsHttpClientV2> {
        let identity = self.identity.as_ref()?;
        let pinned = fingerprint.map(str::to_ascii_uppercase);
        LsHttpClientV2::try_new(&identity.key, &identity.certificate, pinned, Some(timeout)).ok()
    }

    /// Remembers a device that contacted this one.
    pub async fn observe(&mut self, host: String, info: &RegisterDtoV2) {
        let own = self
            .identity
            .as_ref()
            .is_some_and(|it| it.fingerprint == info.fingerprint);
        if own {
            return;
        }
        let device = DiscoveredDevice {
            alias: info.alias.clone(),
            version: info.version.clone(),
            device_model: info.device_model.clone(),
            device_type: info.device_type.clone(),
            fingerprint: info.fingerprint.clone(),
            channel: DeviceChannel::Http(HttpChannel {
                host,
                port: info.port,
                protocol: info.protocol,
            }),
            download: info.download,
        };
        if self.visibility() != Visibility::Everyone {
            // The discovery would introduce itself to the device.
            if info.protocol == ProtocolType::Https {
                self.add_found(Found {
                    device,
                    seen: SystemTime::now(),
                });
            }
        } else if let Some(network) = &self.network {
            network.discovery.observe_inbound(device).await;
        }
    }

    pub fn add_found(&mut self, found: Found) {
        self.found
            .insert(found.device.fingerprint.to_ascii_uppercase(), found);
        self.report_devices();
    }

    fn internal_event(&mut self, event: Internal) {
        match event {
            Internal::Dialed {
                fingerprint,
                channel,
                result,
            } => {
                if let Some(network) = &self.network {
                    network
                        .discovery
                        .report_outbound(&fingerprint, channel, result);
                }
            }
            Internal::SendStarted { id, session } => {
                if let Some(sending) = self.sending.get_mut(&id) {
                    sending.session = Some(session);
                }
            }
            Internal::Sent(sent) => self.record(sent),
            Internal::SendEnded {
                id,
                state,
                error,
                retry,
            } => {
                self.send_ended(id, state, error, retry);
            }
            Internal::Locate { fingerprint, reply } => {
                let target = self.target(&fingerprint);
                let _ = reply
                    .send(target.and_then(|(device, channel)| Some((device.address?, channel))));
            }
            Internal::Convert { id, path, reply } => {
                self.conversions.insert(id.clone(), reply);
                self.emit(Event::Convert { id, path });
            }
            Internal::Received {
                session,
                file,
                result,
            } => self.received(&session, file, result),
            Internal::SearchEnded {
                generation,
                started,
            } => {
                if generation == self.generation {
                    self.searching = false;
                    self.seen_after = Some(started);
                    self.emit(Event::Searching { active: false });
                    self.report_devices();
                }
            }
            Internal::Found { generation, found } => {
                if generation == self.generation {
                    self.add_found(*found);
                }
            }
            Internal::LinkFiles {
                files,
                pin,
                encryption,
            } => {
                if files.files.is_empty() {
                    let text = self.tr("There are no readable files to share.", &[]);
                    return self.emit(Event::Notice { text });
                }
                self.link = Some(Link {
                    kind: LinkKind::Share,
                    encryption,
                    pin,
                    files: files.files,
                    sources: files.sources,
                });
                self.restart = true;
                self.update_audience();
            }
            Internal::Paired { device } => self.paired(device),
            Internal::Watched { folder, files } => self.watched_folder(folder, files),
        }
    }

    /// Adds a file or message to the history and the statistics.
    pub fn record(&mut self, sent: Sent) {
        let Sent {
            incoming,
            device,
            name,
            size,
            path,
        } = sent;
        let moment = now();
        let offset = self.platform.as_ref().map_or(0, |it| it.utc_offset);
        if path.is_some() {
            let day = day(moment, offset);
            self.statistics
                .add(day, &device.fingerprint, &device.name, incoming, size);
            self.statistics_changed = true;
        }
        if self.settings.keep_history {
            let entry = HistoryEntry {
                id: uuid::Uuid::new_v4().to_string(),
                date: moment,
                incoming,
                name,
                device: device.name,
                fingerprint: device.fingerprint,
                size,
                path,
            };
            self.history.insert(0, entry);
            self.history.truncate(HISTORY_LIMIT);
            self.history_changed = true;
        }
    }

    // MARK: Links

    pub fn receives_from_browsers(&self) -> bool {
        self.link
            .as_ref()
            .is_some_and(|it| it.kind == LinkKind::Receive)
    }

    fn web_event(&mut self, event: WebDownloadEvent) {
        match event {
            WebDownloadEvent::PrepareDownload {
                ip,
                session_id,
                user_agent,
                decision_tx,
            } => {
                self.downloads.insert(session_id.clone(), decision_tx);
                self.emit(Event::DownloadRequest {
                    id: session_id,
                    host: ip.to_string(),
                    browser: user_agent.as_deref().map(files::printable),
                });
            }
            WebDownloadEvent::FileDownload {
                session_id,
                file_id,
                file,
                content_tx,
            } => {
                // Dropping `content_tx` fails a download after sharing ended.
                if let Some(source) = self.link.as_ref().and_then(|it| it.sources.get(&file_id)) {
                    let _ = content_tx.send(source.content());
                    self.emit(Event::Downloading {
                        host: session_id,
                        name: file.file_name,
                    });
                }
            }
        }
    }
}

fn last_seen(device: &StatefulDevice) -> SystemTime {
    let time = |channel: &ChannelState| {
        let outbound = match channel.outbound {
            Outbound::Reachable(time) => Some(time),
            Outbound::Untested | Outbound::Failed(_) => None,
        };
        outbound.max(channel.inbound)
    };
    device
        .channels
        .values()
        .filter_map(time)
        .max()
        .unwrap_or(SystemTime::UNIX_EPOCH)
}

pub fn kind(device_type: &Option<DeviceType>) -> String {
    match device_type {
        Some(DeviceType::Mobile) => "mobile",
        Some(DeviceType::Web) => "web",
        Some(DeviceType::Headless) => "headless",
        Some(DeviceType::Server) => "server",
        Some(DeviceType::Desktop) | None => "desktop",
    }
    .to_string()
}

pub fn offline(known: &KnownDevice) -> Device {
    let name = known.nickname.trim();
    Device {
        fingerprint: known.fingerprint.clone(),
        name: if name.is_empty() { &known.alias } else { name }.to_string(),
        alias: known.alias.clone(),
        model: known.model.clone(),
        kind: known.kind.clone(),
        icon: known.icon.clone(),
        address: known.address.clone(),
        favorite: known.favorite,
        paired: known.paired,
        online: false,
    }
}
