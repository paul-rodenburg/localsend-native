//! What the engine keeps about sending: running transfers, the queue for
//! devices that are away, and the watched folder.

use crate::engine::{Engine, Internal, offline, same};
use crate::files;
use crate::limiter::Speed;
use crate::network::introduction;
use crate::protocol::*;
use crate::send::{Sending, Task};
use crate::settings::{Queued, Seen, Watched};
use std::path::{Path, PathBuf};
use std::sync::Arc;
use std::sync::atomic::{AtomicBool, AtomicU64, Ordering};
use std::time::{Duration, Instant, SystemTime};
use tokio::sync::mpsc;
use tokio_util::sync::CancellationToken;

/// Browsers and other programs use these for files that are not complete.
const UNFINISHED: &[&str] = &["crdownload", "download", "part", "partial", "tmp"];

impl Engine {
    pub fn send(&mut self, id: String, fingerprint: &str, items: Vec<Item>) {
        let listed = self
            .devices
            .iter()
            .find(|it| same(&it.fingerprint, fingerprint))
            .cloned();
        // A favorite that is away is still in the discovery for a while.
        let away = listed.as_ref().is_some_and(|it| !it.online);
        if !away && self.target(fingerprint).is_some() {
            return self.begin(id, fingerprint, items, false);
        }
        let Some(device) = listed.or_else(|| self.known(fingerprint).map(offline)) else {
            let error = self.tr("The device is no longer nearby.", &[]);
            return self.report_state(&id, TransferState::Failed, Some(error));
        };
        self.queue.push(Queued { id, device, items });
        self.queue_changed();
        self.report_queue();
    }

    fn begin(&mut self, id: String, fingerprint: &str, items: Vec<Item>, queued: bool) {
        let target = self.target(fingerprint);
        let (Some((device, channel)), Some(network), Some(identity)) =
            (target, &self.network, &self.identity)
        else {
            return;
        };
        let Some(address) = device.address.clone() else {
            return;
        };
        let (pins, pins_rx) = mpsc::unbounded_channel();
        let sending = Sending {
            device: device.clone(),
            host: address.host.clone(),
            session: None,
            cancel: CancellationToken::new(),
            by_peer: Arc::new(AtomicBool::new(false)),
            sent: Arc::new(AtomicU64::new(0)),
            reported: 0,
            speed: Speed::default(),
            pins,
            queued: queued.then(|| items.clone()),
        };
        let task = Task {
            id: id.clone(),
            device,
            address,
            channel,
            items,
            checksums: self.settings.create_checksums,
            convert: self.settings.convert_photos,
            compatibility: self.settings.compatibility,
            language: self.language().to_string(),
            introduction: introduction(&network.config, identity, network.encryption),
            certificate: identity.certificate.clone(),
            key: identity.key.clone(),
            cancel: sending.cancel.clone(),
            by_peer: sending.by_peer.clone(),
            sent: sending.sent.clone(),
            limiter: self.limiter.clone(),
            pins: pins_rx,
            emit: self.emitter(),
            internal: self.internal.clone(),
        };
        self.sending.insert(id, sending);
        tokio::spawn(task.run());
    }

    pub fn cancel(&mut self, id: &str) {
        if let Some(index) = self.queue.iter().position(|it| it.id == id) {
            self.queue.remove(index);
            self.queue_changed();
            self.report_state(id, TransferState::Cancelled, None);
        } else if let Some(sending) = self.sending.get(id) {
            sending.cancel.cancel();
        } else {
            self.cancel_receiving(id);
        }
    }

    pub fn send_ended(
        &mut self,
        id: String,
        state: TransferState,
        error: Option<String>,
        retry: bool,
    ) {
        if let Some(sending) = self.sending.remove(&id) {
            let bytes = sending.sent.load(Ordering::Relaxed);
            self.emit(Event::Progress {
                id: id.clone(),
                bytes,
                speed: 0,
            });
            if let (true, Some(items)) = (retry, sending.queued) {
                let device = sending.device;
                let later = Instant::now() + Duration::from_secs(30);
                self.retries.insert(device.fingerprint.clone(), later);
                self.queue.push(Queued { id, device, items });
                self.queue_changed();
                return self.report_queue();
            }
        }
        self.report_state(&id, state, error);
    }

    pub fn report_progress(&mut self) {
        let mut events: Vec<Event> = self.receiving_progress().into_iter().collect();
        for (id, sending) in &mut self.sending {
            let bytes = sending.sent.load(Ordering::Relaxed);
            let speed = sending.speed.update(bytes);
            if bytes != sending.reported {
                sending.reported = bytes;
                events.push(Event::Progress {
                    id: id.clone(),
                    bytes,
                    speed,
                });
            }
        }
        events.into_iter().for_each(|event| self.emit(event));
    }

    // MARK: Queue

    fn queue_changed(&self) {
        self.save("queue.json", &self.queue);
    }

    pub fn report_queue(&self) {
        for Queued { id, device, items } in &self.queue {
            let name = |item: &Item| match item {
                Item::Path(path) => path
                    .file_name()
                    .map(|it| it.to_string_lossy().into_owned())
                    .unwrap_or_default(),
                Item::Text(text) => text.lines().next().unwrap_or_default().to_string(),
            };
            let size = |item: &Item| match item {
                Item::Path(path) => std::fs::metadata(path).map_or(0, |it| it.len()),
                Item::Text(text) => text.len() as u64,
            };
            let files = items.iter().enumerate().map(|(index, item)| File {
                id: index.to_string(),
                name: files::printable(&name(item)),
                size: size(item),
                mime: String::new(),
            });
            self.emit(Event::Transfer {
                id: id.clone(),
                incoming: false,
                device: device.clone(),
                files: files.collect(),
            });
            self.report_state(id, TransferState::Queued, None);
        }
    }

    /// Starts one queued transfer for every device that is nearby again.
    pub fn send_queued(&mut self) {
        let now = Instant::now();
        self.retries.retain(|_, time| *time > now);
        let mut start = Vec::new();
        for (index, queued) in self.queue.iter().enumerate() {
            let fingerprint = &queued.device.fingerprint;
            let online = self
                .devices
                .iter()
                .any(|it| it.online && same(&it.fingerprint, fingerprint));
            let busy = self
                .sending
                .values()
                .any(|it| same(&it.device.fingerprint, fingerprint))
                || start
                    .iter()
                    .any(|it: &usize| same(&self.queue[*it].device.fingerprint, fingerprint));
            let ready = online && !busy && !self.retries.contains_key(fingerprint);
            if ready && self.target(fingerprint).is_some() {
                start.push(index);
            }
        }
        if start.is_empty() {
            return;
        }
        for index in start.into_iter().rev() {
            let Queued { id, device, items } = self.queue.remove(index);
            self.begin(id, &device.fingerprint, items, true);
        }
        self.queue_changed();
    }

    // MARK: Watched folder

    pub fn look_at_watched_folder(&mut self) {
        let Some(watch) = self.settings.watch.as_ref().filter(|_| !self.watching) else {
            return;
        };
        self.watching = true;
        let folder = watch.folder.clone();
        let internal = self.internal.clone();
        tokio::spawn(async move {
            // The delay also tells whether a file is still being written.
            tokio::time::sleep(Duration::from_secs(2)).await;
            let path = folder.clone();
            let listed = tokio::task::spawn_blocking(move || list(&path)).await;
            let files = listed.ok().flatten();
            let folder = if files.is_some() {
                folder
            } else {
                PathBuf::new()
            };
            let files = files.unwrap_or_default();
            let _ = internal.send(Internal::Watched { folder, files }).await;
        });
    }

    pub fn watched_folder(&mut self, folder: PathBuf, files: Seen) {
        self.watching = false;
        let before = std::mem::replace(&mut self.candidates, files.clone());
        let Some(watch) = self.settings.watch.clone().filter(|it| it.folder == folder) else {
            return;
        };
        if self.watched.folder != folder {
            // Only files from now on are sent.
            self.watched = Watched { folder, files };
            return self.save("watched.json", &self.watched);
        }
        let known = self.watched.files.len();
        self.watched
            .files
            .retain(|path, _| files.contains_key(path));
        let mut changed = self.watched.files.len() != known;
        let mut items = Vec::new();
        for (path, state) in files {
            if self.watched.files.get(&path) != Some(&state) && before.get(&path) == Some(&state) {
                self.watched.files.insert(path.clone(), state);
                items.push(Item::Path(path));
                changed = true;
            }
        }
        if changed {
            self.save("watched.json", &self.watched);
        }
        if items.is_empty() {
            return;
        }
        let device = self.known(&watch.fingerprint).map(offline).or_else(|| {
            self.devices
                .iter()
                .find(|it| same(&it.fingerprint, &watch.fingerprint))
                .cloned()
        });
        if let Some(device) = device {
            self.queue.push(Queued {
                id: uuid::Uuid::new_v4().to_string(),
                device,
                items,
            });
            self.queue_changed();
            self.report_queue();
            self.send_queued();
        }
    }

    /// A received file must not be sent on.
    pub fn ignore_in_watched_folder(&mut self, path: &Path) {
        if path.parent() == Some(&self.watched.folder)
            && let Some(state) = state(path)
        {
            self.watched.files.insert(path.to_path_buf(), state);
        }
    }
}

fn state(path: &Path) -> Option<(u64, u64)> {
    let metadata = std::fs::metadata(path).ok().filter(|it| it.is_file())?;
    let modified = metadata
        .modified()
        .ok()?
        .duration_since(SystemTime::UNIX_EPOCH)
        .ok()?;
    Some((metadata.len(), modified.as_millis() as u64))
}

/// The files directly in a folder. `None` when it cannot be read, for example
/// because its disk is not connected.
fn list(folder: &Path) -> Option<Seen> {
    let entries = std::fs::read_dir(folder).ok()?;
    let files = entries.flatten().filter_map(|entry| {
        let path = entry.path();
        let name = entry.file_name().to_string_lossy().into_owned();
        let extension = path
            .extension()
            .map(|it| it.to_string_lossy().to_lowercase());
        let unfinished = extension.is_some_and(|it| UNFINISHED.contains(&it.as_str()));
        if name.starts_with(['.', '~']) || name == "desktop.ini" || unfinished {
            return None;
        }
        let state = state(&path)?;
        Some((path, state))
    });
    Some(files.collect())
}
