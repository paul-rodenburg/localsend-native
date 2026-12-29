//! Runs two engines on this machine and transfers between them.

use localsend_bridge::engine;
use localsend_bridge::protocol::*;
use localsend_bridge::settings::*;
use std::path::{Path, PathBuf};
use std::sync::Arc;
use std::time::Duration;
use tokio::sync::mpsc;

pub struct Peer {
    commands: mpsc::UnboundedSender<Command>,
    events: mpsc::UnboundedReceiver<Event>,
    pub settings: Settings,
    pub folder: PathBuf,
    pub fingerprint: String,
}

fn free_port() -> u16 {
    std::net::TcpListener::bind("0.0.0.0:0")
        .unwrap()
        .local_addr()
        .unwrap()
        .port()
}

fn platform(alias: &str, folder: &Path) -> Platform {
    Platform {
        name: "macOS".to_string(),
        computer_name: alias.to_string(),
        data_folder: folder.join("data"),
        downloads: folder.join("received"),
        language: "en".to_string(),
        utc_offset: 0,
    }
}

impl Peer {
    pub async fn start(alias: &str, change: impl FnOnce(&mut Settings)) -> Self {
        let folder = std::env::temp_dir()
            .canonicalize()
            .unwrap()
            .join(format!("localsend-{alias}-{}", free_port()));
        std::fs::create_dir_all(folder.join("received")).unwrap();
        let mut settings = Settings {
            port: free_port(),
            discovery_timeout: 2000,
            destination: Some(folder.join("received")),
            ..Settings::default()
        };
        change(&mut settings);
        let (commands, commands_rx) = mpsc::unbounded_channel();
        let (events_tx, events) = mpsc::unbounded_channel();
        let emit = Arc::new(move |event| {
            let _ = events_tx.send(event);
        });
        tokio::spawn(engine::run(commands_rx, emit));
        let platform = platform(alias, &folder);
        std::fs::create_dir_all(&platform.data_folder).unwrap();
        let stored = serde_json::to_vec(&settings).unwrap();
        std::fs::write(platform.data_folder.join("settings.json"), stored).unwrap();
        let mut peer = Self {
            commands,
            events,
            settings,
            folder,
            fingerprint: String::new(),
        };
        peer.send(Command::Start { platform });
        peer.fingerprint = peer
            .wait(|event| match event {
                Event::Status {
                    error, fingerprint, ..
                } => {
                    assert_eq!(error, None);
                    Some(fingerprint)
                }
                _ => None,
            })
            .await;
        peer
    }

    pub fn address(&self) -> Address {
        Address {
            host: "127.0.0.1".to_string(),
            port: self.settings.port,
            https: true,
        }
    }

    pub fn send(&self, command: Command) {
        self.commands.send(command).unwrap();
    }

    pub async fn wait<T>(&mut self, mut find: impl FnMut(Event) -> Option<T>) -> T {
        let mut last = None;
        let found = tokio::time::timeout(Duration::from_secs(25), async {
            loop {
                let event = self.events.recv().await.unwrap();
                if matches!(event, Event::State { .. }) {
                    last = Some(format!("{event:?}"));
                }
                if let Some(found) = find(event) {
                    return found;
                }
            }
        })
        .await;
        found.unwrap_or_else(|_| panic!("the event did not arrive, the last state was {last:?}"))
    }

    pub async fn state(&mut self, expected: TransferState) -> Option<String> {
        self.wait(|event| match event {
            Event::State { state, error, .. } if state == expected => Some(error),
            _ => None,
        })
        .await
    }

    pub async fn request(&mut self) -> (String, Vec<File>, Option<String>, bool) {
        self.wait(|event| match event {
            Event::Request {
                id,
                files,
                message,
                verified,
                ..
            } => Some((id, files, message, verified)),
            _ => None,
        })
        .await
    }

    pub async fn find(&mut self, other: &Peer) -> String {
        self.send(Command::Probe {
            address: Address {
                host: "127.0.0.1".to_string(),
                port: other.settings.port,
                https: true,
            },
        });
        let folder = other.folder.file_name().unwrap().to_string_lossy();
        let alias = folder
            .strip_prefix("localsend-")
            .unwrap()
            .rsplit_once('-')
            .unwrap()
            .0
            .to_string();
        self.wait(|event| match event {
            Event::Devices { devices } => devices
                .into_iter()
                .find(|it| it.online && it.alias == alias)
                .map(|it| it.fingerprint),
            _ => None,
        })
        .await
    }

    pub fn offer(&self, fingerprint: &str, items: Vec<Item>) {
        self.send(Command::Send {
            id: "transfer".to_string(),
            fingerprint: fingerprint.to_string(),
            items,
        });
    }

    pub fn write(&self, name: &str, content: &[u8]) -> PathBuf {
        let path = self.folder.join(name);
        std::fs::create_dir_all(path.parent().unwrap()).unwrap();
        std::fs::write(&path, content).unwrap();
        path
    }

    pub fn received(&self, name: &str) -> PathBuf {
        self.folder.join("received").join(name)
    }
}

impl Drop for Peer {
    fn drop(&mut self) {
        let _ = std::fs::remove_dir_all(&self.folder);
    }
}

pub fn files_in(folder: &Path) -> usize {
    std::fs::read_dir(folder).unwrap().count()
}

#[tokio::test(flavor = "multi_thread")]
async fn sends_the_accepted_files_of_a_folder() {
    let mut sender = Peer::start("sender-folder", |it| it.create_checksums = true).await;
    let mut receiver = Peer::start("receiver-folder", |_| {}).await;
    let fingerprint = sender.find(&receiver).await;
    let large = vec![7u8; 30_000_000];
    sender.write("trip/day/large.bin", &large);
    sender.write("trip/declined.txt", b"no");
    let trip = sender.folder.join("trip");
    sender.offer(&fingerprint, vec![Item::Path(trip)]);

    let (id, files, message, verified) = receiver.request().await;
    assert!(verified);
    assert_eq!(message, None);
    assert_eq!(files.len(), 2);
    let accepted = files
        .iter()
        .find(|file| file.name == "trip/day/large.bin")
        .unwrap();
    receiver.send(Command::Answer {
        id,
        files: Some(vec![accepted.id.clone()]),
    });

    let path = receiver
        .wait(|event| match event {
            Event::FileState { path, .. } => Some(path),
            _ => None,
        })
        .await;
    assert_eq!(path, Some(receiver.received("trip/day/large.bin")));
    assert_eq!(receiver.state(TransferState::Finished).await, None);
    assert_eq!(sender.state(TransferState::Finished).await, None);
    assert_eq!(
        std::fs::read(receiver.received("trip/day/large.bin")).unwrap(),
        large
    );
    assert!(!receiver.received("trip/declined.txt").exists());
}

#[tokio::test(flavor = "multi_thread")]
async fn sends_a_message_and_handles_a_decline() {
    let mut sender = Peer::start("sender-message", |_| {}).await;
    let mut receiver = Peer::start("receiver-message", |_| {}).await;
    let fingerprint = sender.find(&receiver).await;

    sender.offer(&fingerprint, vec![Item::Text("Hello 👋".to_string())]);
    let (id, _, message, _) = receiver.request().await;
    assert_eq!(message.as_deref(), Some("Hello 👋"));
    assert!(!id.is_empty());
    sender.state(TransferState::Finished).await;

    let file = sender.write("a.txt", b"a");
    sender.offer(&fingerprint, vec![Item::Path(file)]);
    let (id, ..) = receiver.request().await;
    receiver.send(Command::Answer { id, files: None });
    sender.state(TransferState::Declined).await;
    assert_eq!(files_in(&receiver.folder.join("received")), 0);
}

#[tokio::test(flavor = "multi_thread")]
async fn asks_for_the_pin_again() {
    let mut sender = Peer::start("sender-pin", |_| {}).await;
    let mut receiver = Peer::start("receiver-pin", |it| {
        (it.require_pin, it.pin) = (true, "1234".to_string())
    })
    .await;
    let fingerprint = sender.find(&receiver).await;
    let file = sender.write("a.txt", b"a");
    sender.offer(&fingerprint, vec![Item::Path(file)]);

    let pin = |pin: &str| Command::Pin {
        id: "transfer".to_string(),
        pin: pin.to_string(),
    };
    sender.state(TransferState::Pin).await;
    sender.send(pin("1111"));
    sender.state(TransferState::PinInvalid).await;
    sender.send(pin("1234"));
    let (id, files, ..) = receiver.request().await;
    receiver.send(Command::Answer {
        id,
        files: Some(vec![files[0].id.clone()]),
    });
    sender.state(TransferState::Finished).await;
}

#[tokio::test(flavor = "multi_thread")]
async fn withdraws_a_request() {
    let mut sender = Peer::start("sender-cancel", |_| {}).await;
    let mut receiver = Peer::start("receiver-cancel", |_| {}).await;
    let fingerprint = sender.find(&receiver).await;
    let file = sender.write("a.txt", b"a");
    sender.offer(&fingerprint, vec![Item::Path(file)]);
    let (id, ..) = receiver.request().await;
    sender.send(Command::Cancel {
        id: "transfer".to_string(),
    });
    sender.state(TransferState::Cancelled).await;
    let ended = receiver
        .wait(|event| match event {
            Event::RequestEnded { id } => Some(id),
            _ => None,
        })
        .await;
    assert_eq!(ended, id);
}

#[tokio::test(flavor = "multi_thread")]
async fn the_receiver_cancels_a_running_transfer() {
    let mut sender = Peer::start("sender-stop", |_| {}).await;
    let mut receiver = Peer::start("receiver-stop", |_| {}).await;
    let fingerprint = sender.find(&receiver).await;
    // Sparse, so it takes no space here. Many files leave time to cancel.
    let folder = sender.folder.join("many");
    std::fs::create_dir(&folder).unwrap();
    for number in 0..40 {
        let file = std::fs::File::create(folder.join(format!("{number}.bin"))).unwrap();
        file.set_len(50_000_000).unwrap();
    }
    sender.offer(&fingerprint, vec![Item::Path(folder)]);
    let (id, files, ..) = receiver.request().await;
    let all = files.into_iter().map(|file| file.id).collect();
    receiver.send(Command::Answer {
        id: id.clone(),
        files: Some(all),
    });
    receiver
        .wait(|event| matches!(event, Event::FileState { .. }).then_some(()))
        .await;
    receiver.send(Command::Cancel { id });
    receiver.state(TransferState::Cancelled).await;
    sender.state(TransferState::CancelledByPeer).await;
}

#[tokio::test(flavor = "multi_thread")]
async fn reports_a_port_that_is_in_use() {
    let first = Peer::start("first", |_| {}).await;
    let (commands, commands_rx) = mpsc::unbounded_channel();
    let (events_tx, mut events) = mpsc::unbounded_channel();
    tokio::spawn(engine::run(
        commands_rx,
        Arc::new(move |event| {
            let _ = events_tx.send(event);
        }),
    ));
    let folder = first.folder.join("second");
    std::fs::create_dir_all(folder.join("data")).unwrap();
    let stored = serde_json::to_vec(&first.settings).unwrap();
    std::fs::write(folder.join("data/settings.json"), stored).unwrap();
    commands
        .send(Command::Start {
            platform: platform("second", &folder),
        })
        .unwrap();
    let event = tokio::time::timeout(Duration::from_secs(10), async {
        loop {
            let event = events.recv().await;
            if matches!(event, Some(Event::Status { .. })) {
                return event;
            }
        }
    })
    .await
    .unwrap();
    let Some(Event::Status {
        error: Some(_),
        port_in_use,
        ..
    }) = event
    else {
        panic!("expected an error, got {event:?}");
    };
    assert!(port_in_use);
}

async fn link(peer: &mut Peer, expected: Option<LinkKind>) -> (String, String) {
    let port = peer.settings.port;
    peer.wait(|event| match event {
        Event::Status {
            link, error, links, ..
        } if link == expected => {
            assert_eq!(error, None);
            let scheme = links
                .first()
                .and_then(|it| it.split(':').next())
                .unwrap_or("https");
            Some((format!("{scheme}://127.0.0.1:{port}"), scheme.to_string()))
        }
        _ => None,
    })
    .await
}

#[tokio::test(flavor = "multi_thread")]
async fn browsers_download_and_upload() {
    let mut peer = Peer::start("link", |_| {}).await;
    let browser = reqwest::Client::builder().no_proxy().build().unwrap();
    let file = peer.write("a.txt", b"shared");
    peer.send(Command::ShareLink {
        items: vec![Item::Path(file)],
        pin: None,
        encryption: false,
    });
    let (url, scheme) = link(&mut peer, Some(LinkKind::Share)).await;
    assert_eq!(scheme, "http");
    let api = format!("{url}/api/localsend/v2");

    let request = tokio::spawn(browser.post(format!("{api}/prepare-download")).send());
    let id = peer
        .wait(|event| match event {
            Event::DownloadRequest { id, .. } => Some(id),
            _ => None,
        })
        .await;
    peer.send(Command::AnswerDownload { id, accept: true });
    let offer: serde_json::Value = request.await.unwrap().unwrap().json().await.unwrap();
    let session = offer["sessionId"].as_str().unwrap();
    let file = offer["files"].as_object().unwrap().keys().next().unwrap();
    let content = browser
        .get(format!("{api}/download?sessionId={session}&fileId={file}"))
        .send()
        .await
        .unwrap()
        .text()
        .await
        .unwrap();
    assert_eq!(content, "shared");

    peer.send(Command::ReceiveLink { encryption: false });
    link(&mut peer, Some(LinkKind::Receive)).await;
    let page = browser.get(&url).send().await.unwrap();
    assert!(page.status().is_success());

    // Without the link, only encrypted devices with a certificate get through.
    peer.send(Command::StopLink);
    link(&mut peer, None).await;
    assert!(browser.get(&url).send().await.is_err());
}
