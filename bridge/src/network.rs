//! The HTTP server and the discovery, which always start and stop together
//! because the discovery announces the port and protocol of the server.

use crate::identity::Identity;
use crate::protocol::Address;
use localsend::discovery::{
    DeviceIdentity, DiscoveryConfig, DiscoveryEvent, DiscoveryHandle, HttpChannel,
};
use localsend::http::dto_v2::RegisterDtoV2;
use localsend::http::server::extension::ExtensionConfig;
use localsend::http::server::v2::ServerEventV2;
use localsend::http::server::web::{WebConfig, WebMode};
use localsend::http::server::{ServerConfigV2, ServerHandle, TlsConfig, start_with_extension};
use localsend::http::state::ClientInfo;
use localsend::model::discovery::{DeviceType, PROTOCOL_VERSION_V2, ProtocolType};
use localsend::multicast::{
    DEFAULT_MULTICAST_GROUP, DEFAULT_MULTICAST_GROUP_V6, DEFAULT_PORT, MulticastDevice,
};
use localsend::util::interface::InterfaceFilter;
use std::sync::Arc;
use std::time::Duration;
use tokio::sync::{mpsc, oneshot};

/// The settings that need a restart of the network.
#[derive(Clone, Debug, PartialEq)]
pub struct Config {
    pub alias: String,
    /// `macOS` or `Windows`.
    pub model: String,
    pub port: u16,
    pub encryption: bool,
    pub pin: Option<String>,
    pub verify_checksums: bool,
    pub discovery_timeout: u64,
}

pub struct Network {
    pub config: Config,
    pub server: Arc<ServerHandle>,
    pub discovery: Arc<DiscoveryHandle>,
    pub encryption: bool,
    server_stop: oneshot::Sender<()>,
    discovery_stop: oneshot::Sender<()>,
}

pub fn protocol(https: bool) -> ProtocolType {
    if https {
        ProtocolType::Https
    } else {
        ProtocolType::Http
    }
}

/// How this device introduces itself in requests.
pub fn introduction(config: &Config, identity: &Identity, encryption: bool) -> RegisterDtoV2 {
    RegisterDtoV2 {
        alias: config.alias.clone(),
        version: PROTOCOL_VERSION_V2.to_string(),
        device_model: Some(config.model.clone()),
        device_type: Some(DeviceType::Desktop),
        fingerprint: identity.fingerprint.clone(),
        port: config.port,
        protocol: protocol(encryption),
        download: false,
    }
}

impl Network {
    #[allow(clippy::too_many_arguments)]
    pub async fn start(
        config: &Config,
        identity: &Identity,
        web: WebMode,
        encryption: bool,
        extension: ExtensionConfig,
        server_events: mpsc::Sender<ServerEventV2>,
        discovery_events: mpsc::Sender<DiscoveryEvent>,
    ) -> anyhow::Result<Self> {
        let download = matches!(web, WebMode::Download(_));
        let (server_stop, stop) = oneshot::channel();
        let server = start_with_extension(
            config.port,
            encryption.then(|| TlsConfig {
                cert: identity.certificate.clone(),
                private_key: identity.key.clone(),
            }),
            ClientInfo {
                alias: config.alias.clone(),
                version: PROTOCOL_VERSION_V2.to_string(),
                device_model: Some(config.model.clone()),
                device_type: Some(DeviceType::Desktop),
                token: identity.fingerprint.clone(),
            },
            None,
            Some(ServerConfigV2 {
                pin: config.pin.clone(),
                verify_checksums: config.verify_checksums,
                event_tx: server_events,
            }),
            WebConfig {
                mode: web,
                ..WebConfig::default()
            },
            Some(extension),
            stop,
        )
        .await?;

        let (discovery_stop, stop) = oneshot::channel();
        let discovery = localsend::discovery::start(
            DiscoveryConfig {
                group: DEFAULT_MULTICAST_GROUP,
                group_v6: Some(DEFAULT_MULTICAST_GROUP_V6),
                port: DEFAULT_PORT,
                interface_filter: InterfaceFilter::default(),
                device: MulticastDevice {
                    alias: config.alias.clone(),
                    version: PROTOCOL_VERSION_V2.to_string(),
                    device_model: Some(config.model.clone()),
                    device_type: Some(DeviceType::Desktop),
                    fingerprint: identity.fingerprint.clone(),
                    port: server.port(),
                    protocol: protocol(encryption),
                    download,
                },
                identity: DeviceIdentity {
                    cert_pem: identity.certificate.clone(),
                    private_key_pem: identity.key.clone(),
                },
                timeout: Duration::from_millis(config.discovery_timeout),
                event_tx: Some(discovery_events),
            },
            stop,
        )
        .await;

        Ok(Self {
            config: config.clone(),
            server: Arc::new(server),
            discovery: Arc::new(discovery),
            encryption,
            server_stop,
            discovery_stop,
        })
    }

    /// Stops everything and waits, so that the ports can be bound again.
    pub async fn stop(self) {
        let _ = self.server_stop.send(());
        let _ = self.discovery_stop.send(());
        let limit = Duration::from_secs(3);
        let _ = tokio::join!(
            tokio::time::timeout(limit, self.server.wait_stopped()),
            tokio::time::timeout(limit, self.discovery.wait_stopped()),
        );
    }
}

impl From<&Address> for HttpChannel {
    fn from(address: &Address) -> Self {
        Self {
            host: address.host.clone(),
            port: address.port,
            protocol: protocol(address.https),
        }
    }
}

impl From<&HttpChannel> for Address {
    fn from(channel: &HttpChannel) -> Self {
        Self {
            host: channel.host.clone(),
            port: channel.port,
            https: channel.protocol == ProtocolType::Https,
        }
    }
}
