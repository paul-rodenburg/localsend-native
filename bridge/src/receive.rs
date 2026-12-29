//! Receiving files, and the requests between native apps that let a transfer
//! continue after the connection was lost.
//!
//! The original LocalSend apps never send those requests. For them a file is
//! written to its final place by the core, as the protocol describes.
//!
//! Between native apps, unfinished files are kept as `.localsend/<key>.part`
//! in the destination:
//!
//! 1. After the files were accepted, the sender asks with `resume` how much of
//!    each file is already here. The answer has the size and the hash of it.
//! 2. The sender compares the hash with its own file and confirms with `start`
//!    where each upload begins.
//! 3. When the connection breaks, the sender says `interrupted` as soon as it
//!    is back, and asks for permission again. The receiver recognizes the files
//!    and answers without asking the user.

use crate::engine::{Engine, Internal, same};
use crate::files;
use crate::limiter::{Limiter, Speed};
use crate::network;
use crate::protocol::*;
use crate::send::Sent;
use crate::settings::{Accept, Visibility};
use bytes::Bytes;
use localsend::crypto::hash::{sha256_file_content, sha256_hex};
use localsend::discovery::{DeviceChannel, DiscoveredDevice, HttpChannel};
use localsend::http::server::common::save::FileUploadTarget;
use localsend::http::server::extension::ExtensionRequest;
use localsend::http::server::v2::{PrepareUploadDecisionV2, ServerEventV2, SessionEndReasonV2};
use localsend::model::discovery::ProtocolType;
use localsend::model::transfer::{FileContent, FileDto};
use serde_json::{Value, json};
use std::collections::{HashMap, HashSet};
use std::path::{Path, PathBuf};
use std::sync::Arc;
use std::sync::atomic::{AtomicU64, Ordering};
use std::time::{Duration, Instant, SystemTime};
use tokio::io::{AsyncSeekExt, AsyncWriteExt};
use tokio::sync::{mpsc, oneshot};
use tokio_util::sync::CancellationToken;

/// How long an interrupted transfer waits for the other device.
pub const PATIENCE: Duration = Duration::from_secs(15 * 60);
const PARTS: &str = ".localsend";

pub type Respond = oneshot::Sender<(u16, Value)>;

pub struct Pending {
    pub id: String,
    device: Device,
    files: HashMap<String, FileDto>,
    decision: oneshot::Sender<PrepareUploadDecisionV2>,
}

pub struct Receiving {
    /// The ID that the app knows. It stays the same when the transfer continues.
    pub id: String,
    pub session: String,
    device: Device,
    files: HashMap<String, FileDto>,
    /// Bytes of the files that ended, and of those being written.
    done: u64,
    writing: HashMap<String, Arc<AtomicU64>>,
    finished: HashSet<String>,
    failures: usize,
    error: Option<String>,
    ended: Option<SessionEndReasonV2>,
    reported: u64,
    speed: Speed,
    /// The sender is a native app that can continue.
    resumable: bool,
    /// Where the uploads begin and the checksums, confirmed by the sender.
    offsets: HashMap<String, u64>,
    checksums: HashMap<String, String>,
    /// Stops the writers.
    stop: CancellationToken,
    /// Senders that wait until the writers stopped.
    releases: Vec<Respond>,
}

pub enum SaveError {
    /// The connection was lost. The part is kept.
    Interrupted,
    Failed(String),
}

impl Engine {
    pub async fn server_event(&mut self, event: ServerEventV2) {
        match event {
            ServerEventV2::Register { ip, info } => self.observe(ip.to_string(), &info).await,
            ServerEventV2::PrepareUpload {
                session_id,
                ip,
                info,
                sender_fingerprint,
                files,
                decision_tx,
            } => {
                // The sender is gone when its server was restarted meanwhile.
                if decision_tx.is_closed() {
                    return;
                }
                // Without TLS the fingerprint is only a claim.
                let encryption = self
                    .network
                    .as_ref()
                    .is_some_and(|network| network.encryption);
                let verified = encryption && sender_fingerprint.is_some();
                let browser = sender_fingerprint.is_none();
                let fingerprint = sender_fingerprint.unwrap_or_default();
                if self.refuses(&fingerprint, verified, browser) {
                    let _ = decision_tx.send(PrepareUploadDecisionV2::Decline);
                    return;
                }
                if verified {
                    self.observe(ip.to_string(), &info).await;
                }
                let address = Address {
                    host: ip.to_string(),
                    port: info.port,
                    https: info.protocol == ProtocolType::Https,
                };
                let mut device = self.describe(
                    &DiscoveredDevice {
                        alias: info.alias,
                        version: info.version,
                        device_model: info.device_model,
                        device_type: info.device_type,
                        // Nobody can pass for a known device without proof.
                        fingerprint: if verified {
                            fingerprint.clone()
                        } else {
                            String::new()
                        },
                        channel: DeviceChannel::Http(HttpChannel::from(&address)),
                        download: false,
                    },
                    address,
                );
                device.fingerprint = fingerprint;
                self.pending = Some(Pending {
                    id: session_id.clone(),
                    device: device.clone(),
                    files: files.clone(),
                    decision: decision_tx,
                });
                if verified && self.continue_transfer(&session_id) {
                    return;
                }
                let all = || Some(files.keys().cloned().collect());
                let message = files::message(&files).map(str::to_string);
                let accepted = message.is_none() && self.accepts(&device, verified);
                if accepted {
                    return self.answer(&session_id, all());
                }
                let is_message = message.is_some();
                self.emit(Event::Request {
                    id: session_id.clone(),
                    folder: self.folder(&device, None),
                    device: device.clone(),
                    verified,
                    files: files::describe(files.values()),
                    message: message.clone(),
                });
                if is_message {
                    self.answer(&session_id, Some(Vec::new()));
                    let name = message.unwrap_or_default();
                    let size = name.len() as u64;
                    self.record(Sent {
                        incoming: true,
                        device,
                        name,
                        size,
                        path: None,
                    });
                }
            }
            ServerEventV2::PrepareUploadAborted { session_id } => {
                if self
                    .pending
                    .take_if(|pending| pending.id == session_id)
                    .is_some()
                {
                    self.emit(Event::RequestEnded { id: session_id });
                }
            }
            ServerEventV2::FileUpload {
                session_id,
                file_id,
                file,
                target_tx,
            } => {
                self.receive(session_id, file_id, file, target_tx);
            }
            ServerEventV2::SessionEnd { session_id, reason } => {
                if let Some(it) = self
                    .receiving
                    .as_mut()
                    .filter(|it| it.session == session_id)
                {
                    it.ended = Some(reason);
                    self.finish_receiving();
                } else if reason == SessionEndReasonV2::Cancelled {
                    self.sender_gave_up(&session_id);
                }
            }
            ServerEventV2::CancelReceived { ip, session_id } => {
                self.sender_gave_up(&session_id);
                let host = ip.to_string();
                for sending in self.sending.values() {
                    if sending.host == host && sending.session.as_ref() == Some(&session_id) {
                        sending.by_peer.store(true, Ordering::Relaxed);
                        sending.cancel.cancel();
                    }
                }
            }
            ServerEventV2::ListenerFailed { .. } => self.restart = true,
        }
    }

    /// Whether a request is declined without telling the user.
    fn refuses(&self, fingerprint: &str, verified: bool, browser: bool) -> bool {
        let known = self.known(fingerprint);
        if known.is_some_and(|it| it.blocked) {
            return true;
        }
        if browser && self.receives_from_browsers() {
            return false;
        }
        match self.visibility() {
            Visibility::Everyone => false,
            Visibility::Favorites => {
                !(verified && known.is_some_and(|it| it.favorite || it.paired))
            }
            Visibility::Hidden => true,
        }
    }

    /// Whether files are saved without asking. Without a certificate anyone
    /// could claim to be a known device.
    fn accepts(&self, device: &Device, verified: bool) -> bool {
        let known = self.known(&device.fingerprint).filter(|_| verified);
        if let Some(accept) = known.and_then(|it| it.accept) {
            return accept;
        }
        match self.settings.accept {
            Accept::Off => false,
            Accept::Favorites => known.is_some_and(|it| it.favorite),
            Accept::Everyone => true,
        }
    }

    /// Where a file goes. Folders that are gone are replaced by Downloads.
    fn folder(&self, device: &Device, file: Option<&FileDto>) -> PathBuf {
        let downloads = self
            .platform
            .as_ref()
            .map(|it| it.downloads.clone())
            .unwrap_or_default();
        let usable = |folder: &PathBuf| folder.is_dir();
        let own = self
            .known(&device.fingerprint)
            .and_then(|it| it.folder.clone());
        if let Some(folder) = own.filter(usable) {
            return folder;
        }
        let kind = file.and_then(|it| files::kind(&it.file_type, &it.file_name));
        let rule = self
            .settings
            .folder_rules
            .iter()
            .find(|rule| Some(rule.kind) == kind);
        let folder = rule
            .map(|rule| rule.folder.clone())
            .filter(usable)
            .or_else(|| self.settings.destination.clone().filter(usable))
            .unwrap_or(downloads);
        match self.settings.sender_folders {
            true => folder.join(files::folder_name(&device.name)),
            false => folder,
        }
    }

    pub fn answer(&mut self, id: &str, accepted: Option<Vec<String>>) {
        let Some(mut pending) = self.pending.take_if(|pending| pending.id == id) else {
            return;
        };
        let Some(accepted) = accepted else {
            let _ = pending.decision.send(PrepareUploadDecisionV2::Decline);
            return;
        };
        let accepted: HashSet<String> = accepted.into_iter().collect();
        pending.files.retain(|id, _| accepted.contains(id));
        let ids = pending.files.keys().cloned().collect();
        if pending
            .decision
            .send(PrepareUploadDecisionV2::Accept(ids))
            .is_err()
        {
            return self.emit(Event::RequestEnded { id: id.to_string() });
        }
        if pending.files.is_empty() {
            return;
        }
        self.emit(Event::Transfer {
            id: id.to_string(),
            incoming: true,
            device: pending.device.clone(),
            files: files::describe(pending.files.values()),
        });
        self.report_state(id, TransferState::Active, None);
        self.receiving = Some(Receiving {
            id: id.to_string(),
            session: id.to_string(),
            device: pending.device,
            files: pending.files,
            done: 0,
            writing: HashMap::new(),
            finished: HashSet::new(),
            failures: 0,
            error: None,
            ended: None,
            reported: 0,
            speed: Speed::default(),
            resumable: false,
            offsets: HashMap::new(),
            checksums: HashMap::new(),
            stop: CancellationToken::new(),
            releases: Vec::new(),
        });
    }

    pub fn report_state(&self, id: &str, state: TransferState, error: Option<String>) {
        self.emit(Event::State {
            id: id.to_string(),
            state,
            error,
        });
    }

    fn receive(
        &mut self,
        session: String,
        file_id: String,
        file: FileDto,
        target: oneshot::Sender<FileUploadTarget>,
    ) {
        // Dropping `target` fails the upload.
        let Some(current) = self.receiving.as_ref().filter(|it| it.session == session) else {
            return;
        };
        let folder = self.folder(&current.device, Some(&file));
        let verify = self.settings.verify_checksums;
        let limiter = self.limiter.clone();
        let internal = self.internal.clone();
        let Some(receiving) = &mut self.receiving else {
            return;
        };
        let offset = receiving.offsets.get(&file_id).copied().unwrap_or(0);
        let written = Arc::new(AtomicU64::new(offset));
        receiving.writing.insert(file_id.clone(), written.clone());
        let checksum = receiving
            .checksums
            .get(&file_id)
            .cloned()
            .or_else(|| file.sha256.clone());
        let save = Save {
            part: receiving
                .resumable
                .then(|| part(&folder, &receiving.device.fingerprint, &file)),
            folder,
            offset,
            checksum: checksum.filter(|_| verify),
            file,
            written,
            limiter,
            stop: receiving.stop.clone(),
        };
        tokio::spawn(async move {
            let result = save.run(target).await;
            let _ = internal
                .send(Internal::Received {
                    session,
                    file: file_id,
                    result,
                })
                .await;
        });
    }

    pub fn received(&mut self, session: &str, file: String, result: Result<PathBuf, SaveError>) {
        let Some(receiving) = self.receiving.as_mut().filter(|it| it.session == session) else {
            return;
        };
        receiving.writing.remove(&file);
        let cancelled = receiving.ended == Some(SessionEndReasonV2::Cancelled);
        let (path, error) = match result {
            Ok(path) => {
                receiving.done += receiving.files.get(&file).map_or(0, |file| file.size);
                receiving.finished.insert(file.clone());
                (Some(path), None)
            }
            Err(SaveError::Interrupted) if receiving.resumable && !cancelled => {
                return self.interrupt();
            }
            Err(error) => {
                let error = match error {
                    SaveError::Failed(error) => error,
                    SaveError::Interrupted => self.tr("The connection was lost.", &[]),
                };
                let Some(receiving) = &mut self.receiving else {
                    return;
                };
                receiving.failures += 1;
                receiving.error = Some(error.clone());
                (None, Some(error))
            }
        };
        let Some(receiving) = &self.receiving else {
            return;
        };
        if let (Some(path), Some(dto)) = (&path, receiving.files.get(&file)) {
            let name = path.file_name().map(|it| it.to_string_lossy().into_owned());
            let sent = Sent {
                incoming: true,
                device: receiving.device.clone(),
                name: name.unwrap_or_default(),
                size: dto.size,
                path: Some(path.clone()),
            };
            self.ignore_in_watched_folder(path);
            self.record(sent);
        }
        let state = if error.is_none() {
            FileState::Finished
        } else {
            FileState::Failed
        };
        let id = self
            .receiving
            .as_ref()
            .map(|it| it.id.clone())
            .unwrap_or_default();
        self.emit(Event::FileState {
            id,
            file,
            state,
            path,
            error,
        });
        self.finish_receiving();
    }

    /// The end of the session and the result of its last file race, so the
    /// transfer ends when both are known.
    fn finish_receiving(&mut self) {
        let done = |it: &mut Receiving| it.ended.is_some() && it.writing.is_empty();
        let Some(receiving) = self.receiving.take_if(done) else {
            return;
        };
        let state = match receiving.ended {
            Some(SessionEndReasonV2::Cancelled) => {
                self.remove_parts(&receiving);
                TransferState::CancelledByPeer
            }
            _ if receiving.failures > 0 => TransferState::Failed,
            _ => TransferState::Finished,
        };
        self.emit(Event::Progress {
            id: receiving.id.clone(),
            bytes: receiving.done,
            speed: 0,
        });
        self.report_state(&receiving.id, state, receiving.error);
    }

    pub fn cancel_receiving(&mut self, id: &str) {
        let receiving = match self.receiving.take_if(|it| it.id == id) {
            Some(receiving) => receiving,
            None => {
                let Some(index) = self.interrupted.iter().position(|it| it.0.id == id) else {
                    return;
                };
                self.interrupted.remove(index).0
            }
        };
        receiving.stop.cancel();
        self.report_state(id, TransferState::Cancelled, None);
        self.remove_parts(&receiving);
        let Some(network) = &self.network else { return };
        let server = network.server.clone();
        let address = receiving.device.address.clone();
        let pinned = address
            .as_ref()
            .filter(|it| it.https)
            .map(|_| &receiving.device.fingerprint);
        let client = self.client(pinned.map(String::as_str), Duration::from_secs(5));
        tokio::spawn(async move {
            server.cancel_v2_session(&receiving.session).await;
            // Tells the sender, which would otherwise only see failing uploads.
            if let (Some(client), Some(Address { host, port, https })) = (client, address) {
                let protocol = network::protocol(https);
                let _ = client
                    .cancel(protocol, &host, port, &receiving.session)
                    .await;
            }
        });
    }

    pub fn receiving_progress(&mut self) -> Option<Event> {
        let it = self.receiving.as_mut()?;
        let writing: u64 = it
            .writing
            .values()
            .map(|bytes| bytes.load(Ordering::Relaxed))
            .sum();
        let bytes = it.done + writing;
        let speed = it.speed.update(bytes);
        (std::mem::replace(&mut it.reported, bytes) != bytes).then(|| Event::Progress {
            id: it.id.clone(),
            bytes,
            speed,
        })
    }

    // MARK: Continuing

    /// Makes room for the sender to come back.
    fn interrupt(&mut self) {
        let Some(mut receiving) = self.receiving.take() else {
            return;
        };
        receiving.stop.cancel();
        for respond in receiving.releases.drain(..) {
            let _ = respond.send((200, json!({})));
        }
        if let Some(network) = &self.network {
            let (server, session) = (network.server.clone(), receiving.session.clone());
            tokio::spawn(async move { server.cancel_v2_session(&session).await });
        }
        self.report_state(&receiving.id, TransferState::Interrupted, None);
        self.interrupted.push((receiving, Instant::now()));
    }

    /// Lets go of a transfer that can continue, so that the network can restart.
    pub fn pause_receiving(&mut self) {
        let Some(receiving) = self.receiving.as_ref().filter(|it| it.resumable) else {
            return;
        };
        receiving.stop.cancel();
        if receiving.writing.is_empty() {
            self.interrupt();
        }
    }

    /// Accepts files again that the user already accepted.
    fn continue_transfer(&mut self, session: &str) -> bool {
        let Some(pending) = &self.pending else {
            return false;
        };
        let sender = &pending.device.fingerprint;
        let expected = |receiving: &Receiving| {
            let open: HashSet<_> = receiving
                .files
                .iter()
                .filter(|(id, _)| !receiving.finished.contains(*id))
                .map(|(id, file)| (id, key(sender, file)))
                .collect();
            same(&receiving.device.fingerprint, sender)
                && pending
                    .files
                    .iter()
                    .all(|(id, file)| open.contains(&(id, key(sender, file))))
        };
        let Some(index) = self.interrupted.iter().position(|it| expected(&it.0)) else {
            return false;
        };
        let Some(pending) = self.pending.take() else {
            return false;
        };
        let ids = pending.files.keys().cloned().collect();
        if pending
            .decision
            .send(PrepareUploadDecisionV2::Accept(ids))
            .is_err()
        {
            return true;
        }
        let (mut receiving, _) = self.interrupted.remove(index);
        receiving.session = session.to_string();
        receiving.device = pending.device;
        receiving.ended = None;
        receiving.stop = CancellationToken::new();
        receiving.offsets.clear();
        receiving.speed.reset();
        self.report_state(&receiving.id, TransferState::Active, None);
        self.receiving = Some(receiving);
        true
    }

    /// The sender cancelled a transfer that was already interrupted here.
    fn sender_gave_up(&mut self, session: &str) {
        if let Some(index) = self
            .interrupted
            .iter()
            .position(|it| it.0.session == session)
        {
            let (receiving, _) = self.interrupted.remove(index);
            self.remove_parts(&receiving);
            self.report_state(&receiving.id, TransferState::CancelledByPeer, None);
        }
    }

    pub fn expire_interrupted(&mut self) {
        while let Some(index) = self
            .interrupted
            .iter()
            .position(|it| it.1.elapsed() > PATIENCE)
        {
            // The parts stay, so sending the files again continues them.
            let (receiving, _) = self.interrupted.remove(index);
            let error = self.tr("The connection was lost.", &[]);
            self.report_state(&receiving.id, TransferState::Failed, Some(error));
        }
    }

    /// Answers the sender of the current transfer.
    pub fn resume_request(&mut self, request: ExtensionRequest) {
        let ExtensionRequest {
            fingerprint,
            path,
            query,
            body,
            response_tx,
            ..
        } = request;
        let session = query.get("sessionId").cloned().unwrap_or_default();
        let owned =
            |it: &Receiving| it.session == session && same(&it.device.fingerprint, &fingerprint);
        let interrupted = self.interrupted.iter().any(|it| owned(&it.0));
        let Some(receiving) = self.receiving.as_mut().filter(|it| owned(it)) else {
            let state = if interrupted { "interrupted" } else { "gone" };
            let _ = response_tx.send((200, json!({ "state": state })));
            return;
        };
        match path.as_str() {
            "session" => {
                let state = if receiving.stop.is_cancelled() {
                    "interrupted"
                } else {
                    "active"
                };
                let _ = response_tx.send((200, json!({ "state": state })));
            }
            "interrupted" => {
                receiving.resumable = true;
                receiving.stop.cancel();
                receiving.releases.push(response_tx);
                if receiving.writing.is_empty() {
                    self.interrupt();
                }
            }
            "resume" => {
                receiving.resumable = true;
                let device = receiving.device.clone();
                let open = receiving
                    .files
                    .iter()
                    .filter(|it| !receiving.finished.contains(it.0));
                let open: Vec<_> = open.map(|(id, file)| (id.clone(), file.clone())).collect();
                let mut used = HashSet::new();
                let mut parts = Vec::new();
                for (id, file) in open {
                    let path = part(&self.folder(&device, Some(&file)), &fingerprint, &file);
                    // Two identical files cannot continue the same part.
                    if used.insert(path.clone()) {
                        parts.push((id, file.size, path));
                    }
                }
                tokio::spawn(async move {
                    let mut files = serde_json::Map::new();
                    for (id, size, path) in parts {
                        let length = tokio::fs::metadata(&path).await.map_or(0, |it| it.len());
                        if length == 0 || length > size {
                            continue;
                        }
                        let content = FileContent::Path(path);
                        let token = CancellationToken::new();
                        if let Ok(hash) = sha256_file_content(content, &token, |_| {}).await {
                            files.insert(id, json!({ "offset": length, "sha256": hash }));
                        }
                    }
                    let _ = response_tx.send((200, json!({ "files": files })));
                });
            }
            "start" => {
                for (id, value) in body["files"].as_object().into_iter().flatten() {
                    let Some(file) = receiving.files.get(id) else {
                        continue;
                    };
                    if let Some(offset) = value["offset"].as_u64().filter(|it| *it <= file.size) {
                        receiving.offsets.insert(id.clone(), offset);
                    }
                    if let Some(checksum) = value["sha256"].as_str() {
                        receiving.checksums.insert(id.clone(), checksum.to_string());
                    }
                }
                let _ = response_tx.send((200, json!({})));
            }
            // Dropping the channel answers with 404.
            _ => {}
        }
    }

    // MARK: Parts

    fn remove_parts(&self, receiving: &Receiving) {
        if !receiving.resumable {
            return;
        }
        let parts: Vec<_> = receiving
            .files
            .values()
            .map(|file| {
                let folder = self.folder(&receiving.device, Some(file));
                part(&folder, &receiving.device.fingerprint, file)
            })
            .collect();
        tokio::task::spawn_blocking(move || {
            for part in parts {
                let _ = std::fs::remove_file(&part);
                remove_empty(&part);
            }
        });
    }

    /// Removes parts that nobody continued for a week.
    pub fn remove_old_parts(&self) {
        let mut folders: Vec<PathBuf> = self
            .settings
            .folder_rules
            .iter()
            .map(|it| it.folder.clone())
            .collect();
        folders.extend(self.settings.destination.clone());
        folders.extend(self.platform.as_ref().map(|it| it.downloads.clone()));
        folders.extend(self.known.iter().filter_map(|it| it.folder.clone()));
        tokio::task::spawn_blocking(move || {
            for folder in folders {
                let Ok(entries) = std::fs::read_dir(folder.join(PARTS)) else {
                    continue;
                };
                for entry in entries.flatten() {
                    let path = entry.path();
                    let age = entry
                        .metadata()
                        .and_then(|it| it.modified())
                        .map(|it| it.elapsed());
                    let old = matches!(age, Ok(Ok(age)) if age > Duration::from_secs(7 * 86_400));
                    if old && path.extension().is_some_and(|it| it == "part") {
                        let _ = std::fs::remove_file(&path);
                        remove_empty(&path);
                    }
                }
            }
        });
    }
}

/// Recognizes the same file of the same sender.
fn key(fingerprint: &str, file: &FileDto) -> String {
    let modified = file
        .metadata
        .as_ref()
        .and_then(|it| it.modified.as_deref())
        .unwrap_or("");
    let sender = fingerprint.to_ascii_uppercase();
    let text = format!("{sender}\n{}\n{}\n{modified}", file.file_name, file.size);
    sha256_hex(text.as_bytes())[..32].to_string()
}

fn part(folder: &Path, fingerprint: &str, file: &FileDto) -> PathBuf {
    folder
        .join(PARTS)
        .join(format!("{}.part", key(fingerprint, file)))
}

/// Removes the folder of the parts when this was the last one.
fn remove_empty(part: &Path) {
    if let Some(folder) = part.parent() {
        let _ = std::fs::remove_dir(folder);
    }
}

struct Save {
    folder: PathBuf,
    file: FileDto,
    /// Where an unfinished file is kept, for senders that can continue.
    part: Option<PathBuf>,
    offset: u64,
    checksum: Option<String>,
    written: Arc<AtomicU64>,
    limiter: Arc<Limiter>,
    stop: CancellationToken,
}

impl Save {
    async fn run(self, target: oneshot::Sender<FileUploadTarget>) -> Result<PathBuf, SaveError> {
        if self.part.is_none() && !self.limiter.active() {
            let path = self.reserve().await?;
            let result = self.write_by_server(&path, target).await;
            if result.is_err() {
                let _ = tokio::fs::remove_file(&path).await;
            }
            return result.map(|()| path);
        }
        let (binary_tx, mut chunks) = mpsc::channel(16);
        let (result_tx, result_rx) = oneshot::channel();
        let _ = target.send(FileUploadTarget::Stream {
            binary_tx,
            result_rx,
        });
        let result = match &self.part {
            Some(part) => self.write_part(part, &mut chunks).await,
            None => self.write_file(&mut chunks).await,
        };
        // The sender counts the file as sent once it is in its final place.
        let _ = result_tx.send(match &result {
            Ok(_) => Ok(()),
            Err(SaveError::Failed(error)) => Err(error.clone()),
            Err(SaveError::Interrupted) => Err("Interrupted".to_string()),
        });
        result
    }

    /// Creates an empty file with a free name.
    async fn reserve(&self) -> Result<PathBuf, SaveError> {
        let (folder, name) = (self.folder.clone(), self.file.file_name.clone());
        let reserved = tokio::task::spawn_blocking(move || {
            std::fs::create_dir_all(&folder)?;
            files::reserve(&folder, &name)
        });
        match reserved.await {
            Ok(Ok(path)) => Ok(path),
            Ok(Err(error)) => Err(SaveError::Failed(error.to_string())),
            Err(error) => Err(SaveError::Failed(error.to_string())),
        }
    }

    async fn write_file(&self, chunks: &mut mpsc::Receiver<Bytes>) -> Result<PathBuf, SaveError> {
        let path = self.reserve().await?;
        match self.write_chunks(&path, chunks).await {
            Ok(()) => Ok(path),
            Err(error) => {
                let _ = tokio::fs::remove_file(&path).await;
                Err(error)
            }
        }
    }

    /// Keeps the part when the connection was lost.
    async fn write_part(
        &self,
        part: &Path,
        chunks: &mut mpsc::Receiver<Bytes>,
    ) -> Result<PathBuf, SaveError> {
        let failed = |error: std::io::Error| SaveError::Failed(error.to_string());
        if let Some(folder) = part.parent() {
            tokio::fs::create_dir_all(folder).await.map_err(failed)?;
        }
        let written = self.write_chunks(part, chunks).await;
        if let Err(SaveError::Interrupted) = written {
            return Err(SaveError::Interrupted);
        }
        let result = match written {
            Ok(()) => match self.reserve().await {
                Ok(path) => match tokio::fs::rename(part, &path).await {
                    Ok(()) => Ok(path),
                    Err(error) => {
                        let _ = tokio::fs::remove_file(&path).await;
                        Err(failed(error))
                    }
                },
                Err(error) => Err(error),
            },
            Err(error) => Err(error),
        };
        if result.is_err() {
            let _ = tokio::fs::remove_file(part).await;
        }
        remove_empty(part);
        result
    }

    /// The server writes the file, as in the original apps.
    async fn write_by_server(
        &self,
        path: &Path,
        target: oneshot::Sender<FileUploadTarget>,
    ) -> Result<(), SaveError> {
        let (progress_tx, mut progress_rx) = mpsc::channel(16);
        let (result_tx, result_rx) = oneshot::channel();
        let _ = target.send(FileUploadTarget::Path {
            path: path.to_path_buf(),
            result_tx,
            progress_tx: Some(progress_tx),
        });
        // The writer can outlive an aborted request and create the file again.
        // It holds the progress channel until it is done.
        let (result, ()) = tokio::join!(result_rx, async {
            while let Some(bytes) = progress_rx.recv().await {
                self.written.store(bytes, Ordering::Relaxed);
            }
        });
        match result {
            Ok(Ok(())) => Ok(()),
            Ok(Err(error)) => Err(SaveError::Failed(error)),
            Err(_) => Err(SaveError::Interrupted),
        }
    }

    /// Writes the file here, from `offset` on and within the speed limit.
    async fn write_chunks(
        &self,
        path: &Path,
        chunks: &mut mpsc::Receiver<Bytes>,
    ) -> Result<(), SaveError> {
        let failed = |error: std::io::Error| SaveError::Failed(error.to_string());
        let mut file = tokio::fs::OpenOptions::new()
            .write(true)
            .create(true)
            .truncate(false)
            .open(path)
            .await
            .map_err(failed)?;
        file.set_len(self.offset).await.map_err(failed)?;
        file.seek(std::io::SeekFrom::Start(self.offset))
            .await
            .map_err(failed)?;
        let mut file = tokio::io::BufWriter::with_capacity(512 * 1024, file);
        let mut length = self.offset;
        let mut stopped = false;
        loop {
            let chunk = tokio::select! {
                biased;
                _ = self.stop.cancelled() => { stopped = true; break }
                chunk = chunks.recv() => chunk,
            };
            let Some(chunk) = chunk else { break };
            length += chunk.len() as u64;
            if length > self.file.size {
                return Err(SaveError::Failed(
                    "The file is larger than announced.".to_string(),
                ));
            }
            self.limiter.pass(chunk.len()).await;
            file.write_all(&chunk).await.map_err(failed)?;
            self.written.store(length, Ordering::Relaxed);
        }
        file.flush().await.map_err(failed)?;
        if stopped || length < self.file.size {
            return Err(SaveError::Interrupted);
        }
        let file = file.into_inner().into_std().await;
        if let Some(expected) = &self.checksum {
            let content = FileContent::Path(path.to_path_buf());
            let actual = sha256_file_content(content, &self.stop, |_| {})
                .await
                .map_err(|_| SaveError::Interrupted)?;
            if !actual.eq_ignore_ascii_case(expected) {
                return Err(SaveError::Failed(
                    "The checksum does not match.".to_string(),
                ));
            }
        }
        if let Some(metadata) = &self.file.metadata {
            let mut times = std::fs::FileTimes::new();
            if let Some(time) = metadata.modified_time() {
                times = times.set_modified(time);
            }
            times = times.set_accessed(metadata.accessed_time().unwrap_or_else(SystemTime::now));
            let _ = file.set_times(times);
        }
        Ok(())
    }
}
