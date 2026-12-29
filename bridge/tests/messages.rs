//! `messages.json` has an example of every message, for tests of the apps.
//! After a change of the protocol, write it again with
//! `UPDATE_MESSAGES=1 cargo test -p localsend-bridge --test messages`.

use localsend_bridge::protocol::*;
use localsend_bridge::settings::*;
use serde_json::{Value, json};
use std::collections::BTreeMap;

fn address() -> Address {
    Address {
        host: "192.168.1.20".to_string(),
        port: 53317,
        https: true,
    }
}

fn device() -> Device {
    Device {
        fingerprint: "AB".repeat(32),
        name: "Phone of Ann".to_string(),
        alias: "Smart Tomato".to_string(),
        model: Some("Pixel".to_string()),
        kind: "mobile".to_string(),
        icon: "phone".to_string(),
        address: Some(address()),
        favorite: true,
        paired: false,
        online: true,
    }
}

fn known() -> KnownDevice {
    KnownDevice {
        fingerprint: "AB".repeat(32),
        alias: "Smart Tomato".to_string(),
        model: Some("Pixel".to_string()),
        kind: "mobile".to_string(),
        address: Some(address()),
        favorite: true,
        blocked: false,
        paired: false,
        nickname: "Phone of Ann".to_string(),
        icon: "phone".to_string(),
        accept: Some(true),
        folder: Some("/Users/ann/Phone".into()),
    }
}

fn settings() -> Settings {
    Settings {
        custom_name: "Desk".to_string(),
        destination: Some("/Users/ann/Received".into()),
        folder_rules: vec![FolderRule {
            kind: FileKind::Photos,
            folder: "/Users/ann/Pictures".into(),
        }],
        network_rules: vec![NetworkRule {
            id: "aa:bb".to_string(),
            name: "Home".to_string(),
            visibility: Visibility::Everyone,
        }],
        new_networks: Some(Visibility::Hidden),
        watch: Some(Watch {
            folder: "/Users/ann/Out".into(),
            fingerprint: "AB".repeat(32),
        }),
        ..Settings::default()
    }
}

fn commands() -> Vec<Command> {
    use Command::*;
    let id = || "1".to_string();
    vec![
        Start {
            platform: Platform {
                name: "Windows".to_string(),
                computer_name: "DESKTOP".to_string(),
                data_folder: "C:\\Users\\ann\\AppData\\Local\\LocalSend".into(),
                downloads: "C:\\Users\\ann\\Downloads".into(),
                language: "nl-NL".to_string(),
                utc_offset: 60,
            },
        },
        Settings {
            settings: settings(),
        },
        RandomName,
        SetDevice { device: known() },
        Network {
            network: Some(NetworkName {
                id: "aa:bb".to_string(),
                name: "Home".to_string(),
            }),
        },
        Restart,
        Refresh { scan: true },
        Probe { address: address() },
        Answer {
            id: id(),
            files: Some(vec!["a".to_string()]),
        },
        AnswerDownload {
            id: id(),
            accept: true,
        },
        Send {
            id: id(),
            fingerprint: "AB".repeat(32),
            items: vec![
                Item::Path("/Users/ann/a.txt".into()),
                Item::Text("Hello".to_string()),
            ],
        },
        Pin {
            id: id(),
            pin: "1234".to_string(),
        },
        Cancel { id: id() },
        Converted {
            id: id(),
            path: Some("/tmp/a.jpg".into()),
        },
        ShareLink {
            items: vec![Item::Text("Hello".to_string())],
            pin: None,
            encryption: false,
        },
        ReceiveLink { encryption: true },
        StopLink,
        ShowPairing { active: true },
        Pair {
            code: "localsend-native://pair?…".to_string(),
        },
        Clipboard {
            text: "Hello".to_string(),
        },
        RemoveHistory { ids: vec![id()] },
        ClearHistory,
        ResetStatistics,
        Backup {
            path: "/Users/ann/backup.json".into(),
            app: json!({ "menuBar": true }),
        },
        Restore {
            path: "/Users/ann/backup.json".into(),
        },
        Check {
            address: Some(address()),
        },
    ]
}

fn events() -> Vec<Event> {
    use Event::*;
    let id = || "1".to_string();
    let files = || {
        vec![localsend_bridge::protocol::File {
            id: "a".to_string(),
            name: "trip/a.jpg".to_string(),
            size: 5_000_000_000,
            mime: "image/jpeg".to_string(),
        }]
    };
    let amount = Amount {
        sent: 10,
        received: 20,
        sent_files: 1,
        received_files: 2,
    };
    let mut events = vec![
        Settings {
            settings: settings(),
        },
        KnownDevices {
            devices: vec![known()],
        },
        History {
            entries: vec![HistoryEntry {
                id: id(),
                date: 1_798_502_400_000,
                incoming: true,
                name: "a.jpg".to_string(),
                device: "Phone of Ann".to_string(),
                fingerprint: "AB".repeat(32),
                size: 10,
                path: Some("/Users/ann/a.jpg".into()),
            }],
        },
        Statistics {
            statistics: localsend_bridge::settings::Statistics {
                total: amount,
                days: BTreeMap::from([("2026-12-29".to_string(), amount)]),
                devices: BTreeMap::from([(
                    "AB".repeat(32),
                    DeviceAmount {
                        name: "Phone of Ann".to_string(),
                        amount,
                    },
                )]),
            },
        },
        Visibility {
            visibility: localsend_bridge::settings::Visibility::Favorites,
            network: Some(NetworkName {
                id: "aa:bb".to_string(),
                name: "Home".to_string(),
            }),
        },
        Status {
            port: 53317,
            fingerprint: "CD".repeat(32),
            addresses: vec!["192.168.1.2".to_string()],
            encryption: true,
            link: Some(LinkKind::Share),
            links: vec!["https://192.168.1.2:53317".to_string()],
            error: None,
            port_in_use: false,
            multicast: true,
        },
        Devices {
            devices: vec![device()],
        },
        Searching { active: true },
        Probed {
            host: "192.168.1.20".to_string(),
            found: false,
        },
        Request {
            id: id(),
            device: device(),
            verified: true,
            files: files(),
            message: None,
            folder: "/Users/ann/Downloads".into(),
        },
        RequestEnded { id: id() },
        DownloadRequest {
            id: id(),
            host: "192.168.1.30".to_string(),
            browser: Some("Safari".to_string()),
        },
        Downloading {
            host: "192.168.1.30".to_string(),
            name: "a.jpg".to_string(),
        },
        Transfer {
            id: id(),
            incoming: true,
            device: device(),
            files: files(),
        },
        Progress {
            id: id(),
            bytes: 5_000_000_000,
            speed: 100,
        },
        FileState {
            id: id(),
            file: "a".to_string(),
            state: localsend_bridge::protocol::FileState::Finished,
            path: Some("/Users/ann/a.jpg".into()),
            error: None,
        },
        Convert {
            id: id(),
            path: "/Users/ann/a.heic".into(),
        },
        Pairing {
            code: Some("localsend-native://pair?…".to_string()),
        },
        Paired {
            device: Some(device()),
            error: None,
        },
        Clipboard {
            device: device(),
            text: "Hello".to_string(),
        },
        BackedUp { error: None },
        Restored {
            app: Some(json!({ "menuBar": true })),
            error: None,
        },
        Checked {
            findings: [Level::Good, Level::Warning, Level::Problem]
                .map(|level| Finding {
                    level,
                    title: "Title".to_string(),
                    advice: "Advice".to_string(),
                })
                .to_vec(),
        },
        Notice {
            text: "Text".to_string(),
        },
    ];
    use TransferState::*;
    let states = [
        Queued,
        Preparing,
        Waiting,
        Pin,
        PinInvalid,
        Active,
        Interrupted,
        Finished,
        Failed,
        Declined,
        Busy,
        Cancelled,
        CancelledByPeer,
    ];
    events.extend(states.map(|state| State {
        id: id(),
        state,
        error: None,
    }));
    events
}

#[test]
fn examples_are_complete_and_current() {
    let messages = json!({ "commands": commands(), "events": events() });
    let path = concat!(env!("CARGO_MANIFEST_DIR"), "/messages.json");
    if std::env::var_os("UPDATE_MESSAGES").is_some() {
        std::fs::write(
            path,
            serde_json::to_string_pretty(&messages).unwrap() + "\n",
        )
        .unwrap();
    }
    let saved: Value = serde_json::from_slice(&std::fs::read(path).unwrap()).unwrap();
    assert!(
        saved == messages,
        "messages.json is out of date, see the top of this test"
    );

    // Every variant in the source has an example.
    let source = include_str!("../src/protocol.rs");
    for (name, key) in [("Command", "commands"), ("Event", "events")] {
        let body = source.split(&format!("pub enum {name} {{")).nth(1).unwrap();
        let body = body.split("\n}").next().unwrap();
        for line in body.lines() {
            let variant = line
                .strip_prefix("    ")
                .filter(|it| it.starts_with(|c: char| c.is_ascii_uppercase()));
            let Some(variant) = variant else { continue };
            let variant = variant.split([' ', ',']).next().unwrap();
            let tag = variant[..1].to_lowercase() + &variant[1..];
            let field = &key[..key.len() - 1];
            let found = messages[key]
                .as_array()
                .unwrap()
                .iter()
                .any(|it| it[field] == tag.as_str());
            assert!(found, "{name}::{variant} has no example");
        }
    }
    // And survives the way through JSON.
    for command in saved["commands"].as_array().unwrap() {
        let parsed: Command = serde_json::from_value(command.clone()).unwrap();
        assert_eq!(&serde_json::to_value(parsed).unwrap(), command);
    }
}
