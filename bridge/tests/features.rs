//! The features that the original LocalSend app does not have, and that it
//! keeps working without them.

#[path = "transfers.rs"]
#[allow(dead_code)]
mod transfers;

use localsend_bridge::protocol::*;
use localsend_bridge::settings::*;
use std::sync::Arc;
use std::sync::atomic::{AtomicU64, Ordering};
use std::time::Duration;
use tokio::io::{AsyncReadExt, AsyncWriteExt};
use transfers::Peer;

fn known(peer: &Peer, change: impl FnOnce(&mut KnownDevice)) -> Command {
    let mut device = KnownDevice {
        fingerprint: peer.fingerprint.clone(),
        alias: "known".to_string(),
        address: Some(peer.address()),
        ..KnownDevice::default()
    };
    change(&mut device);
    Command::SetDevice { device }
}

/// Passes connections on, and breaks all of them once `limit` bytes came by.
async fn cable(target: u16, limit: u64) -> (u16, Arc<AtomicU64>) {
    let listener = tokio::net::TcpListener::bind("127.0.0.1:0").await.unwrap();
    let port = listener.local_addr().unwrap().port();
    let total = Arc::new(AtomicU64::new(0));
    let (cut, _) = tokio::sync::broadcast::channel::<()>(4);
    let counter = total.clone();
    tokio::spawn(async move {
        while let Ok((mut client, _)) = listener.accept().await {
            let (total, cut, mut broken) = (counter.clone(), cut.clone(), cut.subscribe());
            tokio::spawn(async move {
                let mut server = tokio::net::TcpStream::connect(("127.0.0.1", target))
                    .await
                    .unwrap();
                let (mut client_in, mut client_out) = client.split();
                let (mut server_in, mut server_out) = server.split();
                let up = async {
                    let mut buffer = vec![0; 65536];
                    while let Ok(count @ 1..) = client_in.read(&mut buffer).await {
                        let before = total.fetch_add(count as u64, Ordering::Relaxed);
                        if before < limit && before + count as u64 >= limit {
                            let _ = cut.send(());
                            return;
                        }
                        if server_out.write_all(&buffer[..count]).await.is_err() {
                            return;
                        }
                    }
                };
                tokio::select! {
                    _ = up => {}
                    _ = tokio::io::copy(&mut server_in, &mut client_out) => {}
                    _ = broken.recv() => {}
                }
            });
        }
    });
    (port, total)
}

async fn through_cable(sender: &mut Peer, receiver: &mut Peer, limit: u64) -> Arc<AtomicU64> {
    // Otherwise the devices also find the direct way to each other.
    assert_eq!(receiver.settings.visibility, Visibility::Favorites);
    receiver.send(known(sender, |it| (it.favorite, it.address) = (true, None)));
    // Before that, the receiver does not answer.
    receiver
        .wait(|event| match event {
            Event::KnownDevices { devices } => (!devices.is_empty()).then_some(()),
            _ => None,
        })
        .await;
    let (port, total) = cable(receiver.settings.port, limit).await;
    let address = Address {
        host: "127.0.0.1".to_string(),
        port,
        https: true,
    };
    sender.send(Command::Probe { address });
    sender
        .wait(|event| matches!(event, Event::Probed { found: true, .. }).then_some(()))
        .await;
    total
}

#[tokio::test(flavor = "multi_thread")]
async fn continues_after_the_connection_broke() {
    const SIZE: usize = 40_000_000;
    let mut sender = Peer::start("resume-from", |it| it.create_checksums = true).await;
    let mut receiver = Peer::start("resume-to", |it| it.visibility = Visibility::Favorites).await;
    let total = through_cable(&mut sender, &mut receiver, 25_000_000).await;
    let content: Vec<u8> = (0..SIZE).map(|it| (it % 251) as u8).collect();
    let files = [
        sender.write("a.txt", b"first"),
        sender.write("large.bin", &content),
    ];
    sender.offer(&receiver.fingerprint, files.map(Item::Path).to_vec());
    let (id, files, ..) = receiver.request().await;
    let all = files.into_iter().map(|file| file.id).collect();
    receiver.send(Command::Answer {
        id: id.clone(),
        files: Some(all),
    });
    receiver.state(TransferState::Interrupted).await;
    sender.state(TransferState::Interrupted).await;
    // Nobody is asked again, and the app sees the same transfer.
    let finished = receiver
        .wait(|event| match event {
            Event::Request { .. } => panic!("asked again"),
            Event::State {
                id,
                state: TransferState::Finished,
                ..
            } => Some(id),
            _ => None,
        })
        .await;
    assert_eq!(finished, id);
    sender.state(TransferState::Finished).await;
    assert_eq!(
        std::fs::read(receiver.received("large.bin")).unwrap(),
        content
    );
    assert_eq!(std::fs::read(receiver.received("a.txt")).unwrap(), b"first");
    assert_eq!(transfers::files_in(&receiver.folder.join("received")), 2);
    // Without continuing, it would be 65 MB.
    let sent = total.load(Ordering::Relaxed);
    assert!(sent < 50_000_000, "{sent} bytes were sent");
}

#[tokio::test(flavor = "multi_thread")]
async fn a_changed_file_starts_over() {
    let mut sender = Peer::start("changed-from", |_| {}).await;
    let mut receiver = Peer::start("changed-to", |it| it.visibility = Visibility::Favorites).await;
    through_cable(&mut sender, &mut receiver, 10_000_000).await;
    let path = sender.write("large.bin", &vec![1; 20_000_000]);
    let modified = std::fs::metadata(&path).unwrap().modified().unwrap();
    sender.offer(&receiver.fingerprint, vec![Item::Path(path.clone())]);
    let (id, files, ..) = receiver.request().await;
    receiver.send(Command::Answer {
        id,
        files: Some(vec![files[0].id.clone()]),
    });
    sender.state(TransferState::Interrupted).await;
    // The same size and date, so only the hash tells.
    let changed = vec![2; 20_000_000];
    std::fs::write(&path, &changed).unwrap();
    std::fs::File::options()
        .write(true)
        .open(&path)
        .unwrap()
        .set_modified(modified)
        .unwrap();
    receiver.state(TransferState::Finished).await;
    assert_eq!(
        std::fs::read(receiver.received("large.bin")).unwrap(),
        changed
    );
}

#[tokio::test(flavor = "multi_thread")]
async fn cancelling_an_interrupted_transfer_leaves_nothing() {
    let mut sender = Peer::start("give-up-from", |_| {}).await;
    let mut receiver = Peer::start("give-up-to", |it| it.visibility = Visibility::Favorites).await;
    through_cable(&mut sender, &mut receiver, 10_000_000).await;
    let path = sender.write("large.bin", &vec![1; 20_000_000]);
    sender.offer(&receiver.fingerprint, vec![Item::Path(path)]);
    let (id, files, ..) = receiver.request().await;
    receiver.send(Command::Answer {
        id,
        files: Some(vec![files[0].id.clone()]),
    });
    sender.state(TransferState::Interrupted).await;
    sender.send(Command::Cancel {
        id: "transfer".to_string(),
    });
    sender.state(TransferState::Cancelled).await;
    receiver.state(TransferState::CancelledByPeer).await;
    tokio::time::sleep(Duration::from_millis(300)).await;
    assert_eq!(transfers::files_in(&receiver.folder.join("received")), 0);
}

/// In the compatibility mode an engine answers and asks like the original app.
#[tokio::test(flavor = "multi_thread")]
async fn works_with_the_original_app_in_both_directions() {
    for (from, to) in [(false, true), (true, false)] {
        let mut sender = Peer::start("original-from", |it| it.compatibility = from).await;
        let mut receiver = Peer::start("original-to", |it| it.compatibility = to).await;
        let fingerprint = sender.find(&receiver).await;
        let path = sender.write("a.bin", &vec![3; 5_000_000]);
        sender.offer(&fingerprint, vec![Item::Path(path)]);
        let (id, files, ..) = receiver.request().await;
        receiver.send(Command::Answer {
            id,
            files: Some(vec![files[0].id.clone()]),
        });
        receiver.state(TransferState::Finished).await;
        sender.state(TransferState::Finished).await;
        assert_eq!(transfers::files_in(&receiver.folder.join("received")), 1);
    }
    // A lost connection ends the transfer, as in the original app.
    let mut sender = Peer::start("lost-from", |_| {}).await;
    let mut receiver = Peer::start("lost-to", |it| {
        (it.compatibility, it.visibility) = (true, Visibility::Favorites);
    })
    .await;
    through_cable(&mut sender, &mut receiver, 10_000_000).await;
    let path = sender.write("large.bin", &vec![1; 20_000_000]);
    sender.offer(&receiver.fingerprint, vec![Item::Path(path)]);
    let (id, files, ..) = receiver.request().await;
    receiver.send(Command::Answer {
        id,
        files: Some(vec![files[0].id.clone()]),
    });
    assert!(sender.state(TransferState::Failed).await.is_some());
    receiver.state(TransferState::Failed).await;
    assert_eq!(transfers::files_in(&receiver.folder.join("received")), 0);
}

#[tokio::test(flavor = "multi_thread")]
async fn sends_when_the_device_is_back() {
    let mut sender = Peer::start("queue-from", |_| {}).await;
    let mut receiver = Peer::start("queue-to", |_| {}).await;
    // Known, but its last address is wrong.
    sender.send(known(&receiver, |it| {
        it.favorite = true;
        it.address = None;
    }));
    let path = sender.write("a.txt", b"later");
    sender.offer(&receiver.fingerprint, vec![Item::Path(path)]);
    sender.state(TransferState::Queued).await;
    sender.find(&receiver).await;
    let (id, files, ..) = receiver.request().await;
    receiver.send(Command::Answer {
        id,
        files: Some(vec![files[0].id.clone()]),
    });
    sender.state(TransferState::Finished).await;
    assert_eq!(std::fs::read(receiver.received("a.txt")).unwrap(), b"later");
}

#[tokio::test(flavor = "multi_thread")]
async fn pairs_and_shares_the_clipboard() {
    let mut first = Peer::start("pair-first", |it| it.share_clipboard = true).await;
    let mut second = Peer::start("pair-second", |it| it.share_clipboard = true).await;
    first.send(Command::ShowPairing { active: true });
    let code = first
        .wait(|event| match event {
            Event::Pairing { code } => code,
            _ => None,
        })
        .await;
    let wrong = format!("{}x", code);
    second.send(Command::Pair { code: wrong });
    second
        .wait(|event| matches!(event, Event::Paired { error: Some(_), .. }).then_some(()))
        .await;
    // This computer reaches itself at its own addresses, too.
    second.send(Command::Pair { code: code.clone() });
    for peer in [&mut first, &mut second] {
        peer.wait(|event| match event {
            Event::Paired {
                device: Some(device),
                ..
            } => {
                assert!(device.paired);
                Some(())
            }
            _ => None,
        })
        .await;
    }
    // A code works once.
    second.send(Command::Pair { code });
    second
        .wait(|event| matches!(event, Event::Paired { error: Some(_), .. }).then_some(()))
        .await;

    second.find(&first).await;
    second.send(Command::Clipboard {
        text: "copied".to_string(),
    });
    let text = first
        .wait(|event| match event {
            Event::Clipboard { text, .. } => Some(text),
            _ => None,
        })
        .await;
    assert_eq!(text, "copied");
}

#[tokio::test(flavor = "multi_thread")]
async fn hidden_and_blocked_devices_get_nothing() {
    let mut hidden = Peer::start("hidden", |it| it.visibility = Visibility::Hidden).await;
    let mut other = Peer::start("other", |_| {}).await;
    other.send(Command::Probe {
        address: hidden.address(),
    });
    other
        .wait(|event| matches!(event, Event::Probed { found: false, .. }).then_some(()))
        .await;

    // It can still look and send, without telling its name before that.
    let fingerprint = hidden.find(&other).await;
    let path = hidden.write("a.txt", b"a");
    hidden.offer(&fingerprint, vec![Item::Path(path.clone())]);
    let (id, ..) = other.request().await;
    other.send(Command::Answer { id, files: None });
    hidden.state(TransferState::Declined).await;

    other.send(known(&hidden, |it| it.blocked = true));
    hidden.offer(&fingerprint, vec![Item::Path(path)]);
    hidden
        .wait(|event| match event {
            Event::State {
                state: TransferState::Declined,
                ..
            } => Some(()),
            _ => None,
        })
        .await;

    // Only favorites see the device.
    let mut settings = hidden.settings.clone();
    settings.visibility = Visibility::Favorites;
    hidden.send(Command::Settings { settings });
    other.send(known(&hidden, |_| {}));
    hidden.send(known(&other, |it| it.favorite = true));
    tokio::time::sleep(Duration::from_millis(300)).await;
    other.send(Command::Probe {
        address: hidden.address(),
    });
    other
        .wait(|event| matches!(event, Event::Probed { found: true, .. }).then_some(()))
        .await;
}

#[tokio::test(flavor = "multi_thread")]
async fn files_go_to_their_folders() {
    let mut sender = Peer::start("rules-from", |_| {}).await;
    let mut receiver = Peer::start("rules-to", |it| it.accept = Accept::Everyone).await;
    let photos = receiver.folder.join("photos");
    std::fs::create_dir(&photos).unwrap();
    let mut settings = receiver.settings.clone();
    settings.sender_folders = true;
    settings.folder_rules = vec![FolderRule {
        kind: FileKind::Photos,
        folder: photos.clone(),
    }];
    receiver.send(Command::Settings { settings });
    receiver.send(known(&sender, |it| it.nickname = "My phone".to_string()));
    let fingerprint = sender.find(&receiver).await;
    let files = [
        sender.write("a.jpg", b"photo"),
        sender.write("a.txt", b"text"),
    ];
    sender.offer(&fingerprint, files.map(Item::Path).to_vec());
    receiver.state(TransferState::Finished).await;
    assert!(photos.join("My phone/a.jpg").exists());
    assert!(receiver.received("My phone/a.txt").exists());
    let entries = receiver
        .wait(|event| match event {
            Event::History { entries } if entries.len() == 2 => Some(entries),
            _ => None,
        })
        .await;
    assert!(
        entries
            .iter()
            .all(|it| it.incoming && it.device == "My phone")
    );
}

#[tokio::test(flavor = "multi_thread")]
async fn sends_new_files_of_a_folder_and_converts_photos() {
    let mut sender = Peer::start("watch-from", |it| it.convert_photos = true).await;
    let mut receiver = Peer::start("watch-to", |it| it.accept = Accept::Everyone).await;
    let fingerprint = sender.find(&receiver).await;
    let folder = sender.folder.join("watched");
    sender.write("watched/old.txt", b"old");
    let mut settings = sender.settings.clone();
    settings.watch = Some(Watch {
        folder: folder.clone(),
        fingerprint,
    });
    sender.send(Command::Settings { settings });
    tokio::time::sleep(Duration::from_millis(4500)).await;
    sender.write("watched/new.HEIC", b"heic");
    let (id, path) = sender
        .wait(|event| match event {
            Event::Convert { id, path } => Some((id, path)),
            _ => None,
        })
        .await;
    assert_eq!(path, folder.join("new.HEIC"));
    let jpeg = sender.write("converted.jpg", b"jpeg!");
    sender.send(Command::Converted {
        id,
        path: Some(jpeg.clone()),
    });
    receiver.state(TransferState::Finished).await;
    assert_eq!(
        std::fs::read(receiver.received("new.jpg")).unwrap(),
        b"jpeg!"
    );
    assert!(!receiver.received("old.txt").exists());
    sender.state(TransferState::Finished).await;
    assert!(!jpeg.exists());
}

#[tokio::test(flavor = "multi_thread")]
async fn keeps_to_the_speed_limit() {
    let mut sender = Peer::start("slow-from", |it| it.speed_limit = 2000).await;
    let mut receiver = Peer::start("slow-to", |it| it.accept = Accept::Everyone).await;
    let fingerprint = sender.find(&receiver).await;
    let path = sender.write("a.bin", &vec![0; 6_000_000]);
    let start = std::time::Instant::now();
    sender.offer(&fingerprint, vec![Item::Path(path)]);
    receiver.state(TransferState::Finished).await;
    let seconds = start.elapsed().as_secs_f64();
    assert!((2.0..6.0).contains(&seconds), "{seconds} seconds");
}

#[tokio::test(flavor = "multi_thread")]
async fn backups_restore_settings_and_devices() {
    let mut first = Peer::start("backup", |it| it.speed_limit = 5).await;
    let mut second = Peer::start("restore", |_| {}).await;
    first.send(known(&second, |it| it.favorite = true));
    let other = KnownDevice {
        fingerprint: "AA".into(),
        favorite: true,
        ..KnownDevice::default()
    };
    first.send(Command::SetDevice { device: other });
    let path = first.folder.join("backup.json");
    first.send(Command::Backup {
        path: path.clone(),
        app: serde_json::json!({ "menuBar": false }),
    });
    first
        .wait(|event| matches!(event, Event::BackedUp { error: None }).then_some(()))
        .await;
    second.send(Command::Restore { path });
    let devices = second
        .wait(|event| match event {
            Event::KnownDevices { devices } if !devices.is_empty() => Some(devices),
            _ => None,
        })
        .await;
    // Not itself.
    assert_eq!(devices.len(), 1);
    let app = second
        .wait(|event| match event {
            Event::Settings { settings } => {
                assert_eq!(settings.speed_limit, 5);
                None
            }
            Event::Restored { app, error: None } => app,
            _ => None,
        })
        .await;
    assert_eq!(app["menuBar"], false);
}

#[tokio::test(flavor = "multi_thread")]
async fn the_check_explains_what_is_wrong() {
    let mut peer = Peer::start("check", |_| {}).await;
    let other = Peer::start("answers", |_| {}).await;
    let mut check = async |address| {
        peer.send(Command::Check {
            address: Some(address),
        });
        peer.wait(|event| match event {
            Event::Checked { findings } => findings.last().cloned(),
            _ => None,
        })
        .await
    };
    let found = check(other.address()).await;
    assert_eq!(
        (found.level, found.title.as_str()),
        (Level::Good, "answers answers at 127.0.0.1.")
    );
    let closed = check(Address {
        port: 1,
        ..other.address()
    })
    .await;
    assert_eq!(
        closed.title,
        "127.0.0.1 is there, but LocalSend is not open."
    );
}
