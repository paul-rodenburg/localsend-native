//! Sends files to one device: asks for permission, then uploads one by one.
//!
//! Every request to an original LocalSend app is exactly what the protocol
//! describes. Whether the receiver can do more is asked first with a request
//! of its own, which other apps answer with 404, see [`crate::receive`].

use crate::engine::{Emit, Internal};
use crate::files::{self, Collection, Source};
use crate::limiter::{Limiter, Speed};
use crate::network::protocol;
use crate::protocol::{Address, Device, Event, File, FileState, Item, TransferState};
use crate::receive::PATIENCE;
use crate::texts;
use bytes::Bytes;
use futures_util::StreamExt;
use localsend::crypto::hash::sha256_file_content;
use localsend::discovery::DeviceChannel;
use localsend::http::client::ClientError;
use localsend::http::client::v2::LsHttpClientV2;
use localsend::http::dto_v2::{PrepareUploadRequestDtoV2, RegisterDtoV2};
use localsend::model::transfer::FileContent;
use localsend::reqwest;
use localsend::util::error::ErrorChain;
use serde_json::{Value, json};
use std::collections::{HashMap, HashSet};
use std::error::Error;
use std::path::PathBuf;
use std::sync::Arc;
use std::sync::atomic::{AtomicBool, AtomicU64, Ordering};
use std::time::{Duration, Instant};
use tokio::sync::{mpsc, oneshot};
use tokio_util::sync::CancellationToken;

/// A file or message that arrived, for the history.
pub struct Sent {
    pub incoming: bool,
    pub device: Device,
    pub name: String,
    pub size: u64,
    /// `None` for a message, whose text is the name.
    pub path: Option<PathBuf>,
}

/// The controls of a running send, kept by the engine.
pub struct Sending {
    pub device: Device,
    pub host: String,
    pub session: Option<String>,
    pub cancel: CancellationToken,
    /// Set before `cancel` when the receiver cancelled.
    pub by_peer: Arc<AtomicBool>,
    pub sent: Arc<AtomicU64>,
    pub reported: u64,
    pub speed: Speed,
    pub pins: mpsc::UnboundedSender<String>,
    /// Goes back to the queue when the device cannot be reached.
    pub queued: Option<Vec<Item>>,
}

/// Everything the task needs to run on its own.
pub struct Task {
    pub id: String,
    pub device: Device,
    pub address: Address,
    pub channel: DeviceChannel,
    pub items: Vec<Item>,
    pub checksums: bool,
    pub convert: bool,
    /// Only uses the original protocol.
    pub compatibility: bool,
    pub language: String,
    pub introduction: RegisterDtoV2,
    pub certificate: String,
    pub key: String,
    pub cancel: CancellationToken,
    pub by_peer: Arc<AtomicBool>,
    pub sent: Arc<AtomicU64>,
    pub limiter: Arc<Limiter>,
    pub pins: mpsc::UnboundedReceiver<String>,
    pub emit: Emit,
    pub internal: mpsc::Sender<Internal>,
}

enum Stop {
    /// The transfer is over. `retry` tells that the device was not there.
    End {
        state: TransferState,
        error: Option<String>,
        retry: bool,
    },
    /// The connection broke, and the receiver can continue later.
    Lost,
}

fn end<T>(state: TransferState) -> Result<T, Stop> {
    Err(Stop::End {
        state,
        error: None,
        retry: false,
    })
}

fn failed<T>(error: impl ToString) -> Result<T, Stop> {
    Err(Stop::End {
        state: TransferState::Failed,
        error: Some(error.to_string()),
        retry: false,
    })
}

/// What was sent so far, across connections.
#[derive(Default)]
struct Progress {
    collection: Collection,
    /// Known once the receiver accepted.
    accepted: Option<Vec<File>>,
    done: HashSet<String>,
    failures: usize,
    error: Option<String>,
    session: String,
    /// The receiver is a native app.
    native: bool,
    pin: Option<String>,
}

impl Task {
    pub async fn run(mut self) {
        let mut progress = Progress::default();
        let mut converted = Vec::new();
        let (state, error, retry) = match self.transfer(&mut progress, &mut converted).await {
            Ok(()) => (TransferState::Finished, None, false),
            Err(Stop::End {
                state,
                error,
                retry,
            }) => (state, error, retry),
            Err(Stop::Lost) => (
                TransferState::Failed,
                Some(self.tr("The connection was lost.", &[])),
                false,
            ),
        };
        let by_peer = self.by_peer.load(Ordering::Relaxed);
        let state = match state {
            TransferState::Cancelled if by_peer => TransferState::CancelledByPeer,
            state => state,
        };
        for path in converted {
            let _ = tokio::fs::remove_file(path).await;
        }
        let _ = self
            .internal
            .send(Internal::SendEnded {
                id: self.id,
                state,
                error,
                retry,
            })
            .await;
    }

    fn tr(&self, text: &str, values: &[&str]) -> String {
        texts::tr(&self.language, text, values)
    }

    fn state(&self, state: TransferState) {
        (self.emit)(Event::State {
            id: self.id.clone(),
            state,
            error: None,
        });
    }

    fn client(&self, timeout: Option<Duration>) -> Result<LsHttpClientV2, Stop> {
        let pinned = self
            .address
            .https
            .then(|| self.device.fingerprint.to_ascii_uppercase());
        LsHttpClientV2::try_new(&self.key, &self.certificate, pinned, timeout).or_else(failed)
    }

    async fn transfer(
        &mut self,
        progress: &mut Progress,
        converted: &mut Vec<PathBuf>,
    ) -> Result<(), Stop> {
        self.state(TransferState::Preparing);
        self.collect(progress, converted).await?;
        if self.address.https && !self.compatibility {
            let client = self.client(Some(Duration::from_secs(2)))?;
            let Address { host, port, .. } = &self.address;
            let answer = client
                .extension(host, *port, "/hello", &[], &json!({}))
                .await;
            let features = answer.unwrap_or_default();
            let features = features["features"].as_array().cloned().unwrap_or_default();
            progress.native = features.iter().any(|it| it == "resume");
        }
        match self.connect(progress, false).await {
            Err(Stop::Lost) => {}
            result => return result,
        }
        self.state(TransferState::Interrupted);
        let mut since = Instant::now();
        while since.elapsed() < PATIENCE {
            tokio::select! {
                _ = self.cancel.cancelled() => {
                    self.tell_cancelled(progress).await;
                    return end(TransferState::Cancelled);
                }
                _ = tokio::time::sleep(Duration::from_secs(2)) => {}
            }
            // The device can have another address on another network.
            let (reply, answer) = oneshot::channel();
            let fingerprint = self.device.fingerprint.clone();
            let _ = self
                .internal
                .send(Internal::Locate { fingerprint, reply })
                .await;
            if let Ok(Some((address, channel))) = answer.await {
                self.address = address;
                self.channel = channel;
            }
            if !self.release(progress).await {
                continue;
            }
            let before = progress.session.clone();
            match self.connect(progress, true).await {
                Err(Stop::Lost) => {}
                result => return result,
            }
            // It was active again, so this is a new loss.
            if progress.session != before {
                self.state(TransferState::Interrupted);
                since = Instant::now();
            }
        }
        Err(Stop::Lost)
    }

    /// Lists, converts and hashes the files.
    async fn collect(
        &mut self,
        progress: &mut Progress,
        converted: &mut Vec<PathBuf>,
    ) -> Result<(), Stop> {
        let items = std::mem::take(&mut self.items);
        let Ok(collection) = tokio::task::spawn_blocking(move || files::collect(&items)).await
        else {
            return failed(self.tr("The files could not be listed.", &[]));
        };
        if let Some(first) = collection.skipped.first() {
            let count = collection.skipped.len().to_string();
            (self.emit)(Event::Notice {
                text: self.tr("{0} items could not be read: {1}", &[&count, first]),
            });
        }
        if collection.files.is_empty() {
            return failed(self.tr("There are no readable files to send.", &[]));
        }
        progress.collection = collection;
        if self.convert {
            self.convert(&mut progress.collection, converted).await?;
        }
        let Collection { files, sources, .. } = &mut progress.collection;
        self.report_files(files::describe(files.values()));
        if self.checksums {
            for (id, file) in files {
                match sha256_file_content(sources[id].content(), &self.cancel, |_| {}).await {
                    Ok(hash) => file.sha256 = Some(hash),
                    Err(_) if self.cancel.is_cancelled() => return end(TransferState::Cancelled),
                    // The upload reports why the file cannot be read.
                    Err(_) => {}
                }
            }
        }
        Ok(())
    }

    fn report_files(&self, files: Vec<File>) {
        (self.emit)(Event::Transfer {
            id: self.id.clone(),
            incoming: false,
            device: self.device.clone(),
            files,
        });
    }

    /// Lets the app make JPEGs of HEIC photos. One that fails is sent as it is.
    async fn convert(
        &self,
        collection: &mut Collection,
        converted: &mut Vec<PathBuf>,
    ) -> Result<(), Stop> {
        let Collection { files, sources, .. } = collection;
        for (id, source) in sources {
            let Source::Path(path) = source else { continue };
            let extension = path.extension().map(|it| it.to_ascii_lowercase());
            if !extension.is_some_and(|it| it == "heic" || it == "heif") {
                continue;
            }
            let (reply, answer) = oneshot::channel();
            let request = Internal::Convert {
                id: uuid::Uuid::new_v4().to_string(),
                path: path.clone(),
                reply,
            };
            let _ = self.internal.send(request).await;
            let answer = tokio::select! {
                _ = self.cancel.cancelled() => return end(TransferState::Cancelled),
                answer = tokio::time::timeout(Duration::from_secs(60), answer) => answer,
            };
            let Ok(Ok(Some(result))) = answer else {
                continue;
            };
            converted.push(result.clone());
            let Ok(metadata) = std::fs::metadata(&result) else {
                continue;
            };
            let Some(file) = files.get_mut(id) else {
                continue;
            };
            if let Some((name, _)) = file.file_name.rsplit_once('.') {
                file.file_name = format!("{name}.jpg");
            }
            file.file_type = "image/jpeg".to_string();
            file.size = metadata.len();
            *source = Source::Path(result);
        }
        Ok(())
    }

    /// Asks for permission and uploads what is still missing.
    async fn connect(&mut self, progress: &mut Progress, again: bool) -> Result<(), Stop> {
        let client = self.client(None)?;
        let Address { host, port, https } = self.address.clone();
        let open = |id: &String| match &progress.accepted {
            Some(accepted) => accepted.iter().any(|it| it.id == *id) && !progress.done.contains(id),
            None => true,
        };
        let mut offered = progress.collection.files.clone();
        offered.retain(|id, _| open(id));
        if progress.native {
            // Sent with `start` instead: the hash of a part would not match.
            offered.values_mut().for_each(|file| file.sha256 = None);
        }

        // Repeats while the receiver asks for a PIN.
        let mut reported = false;
        let response = loop {
            if !again {
                self.state(TransferState::Waiting);
            }
            let result = client
                .prepare_upload(
                    protocol(https),
                    &host,
                    port,
                    None,
                    PrepareUploadRequestDtoV2 {
                        info: self.introduction.clone(),
                        files: offered.clone(),
                    },
                    progress.pin.as_deref(),
                    self.cancel.clone(),
                )
                .await;
            if !reported && let Some(result) = reachability(&result) {
                reported = true;
                let _ = self
                    .internal
                    .send(Internal::Dialed {
                        fingerprint: self.device.fingerprint.clone(),
                        channel: self.channel.clone(),
                        result,
                    })
                    .await;
            }
            match result {
                Ok(result) => match result.response {
                    Some(response) => break response,
                    // A message is complete once the receiver saw it.
                    None => {
                        let Some(message) = files::message(&progress.collection.files) else {
                            return end(TransferState::Declined);
                        };
                        self.record(message.to_string(), message.len() as u64, None)
                            .await;
                        return Ok(());
                    }
                },
                Err(ClientError::Cancelled) => {
                    if again {
                        self.tell_cancelled(progress).await;
                    }
                    return end(TransferState::Cancelled);
                }
                Err(ClientError::StatusCode(error)) => match error.status {
                    401 => {
                        self.state(match progress.pin {
                            Some(_) => TransferState::PinInvalid,
                            None => TransferState::Pin,
                        });
                        tokio::select! {
                            _ = self.cancel.cancelled() => return end(TransferState::Cancelled),
                            answer = self.pins.recv() => progress.pin = answer,
                        }
                    }
                    403 => return end(TransferState::Declined),
                    // The receiver may not have noticed yet that the connection broke.
                    409 if again => return Err(Stop::Lost),
                    409 => {
                        let state = TransferState::Busy;
                        return Err(Stop::End {
                            state,
                            error: None,
                            retry: true,
                        });
                    }
                    429 => return failed(self.tr("Too many attempts. Try again later.", &[])),
                    status => {
                        let reason = error.message.map(|text| files::printable(&text));
                        return failed(self.tr(
                            "The device answered with error {0}. {1}",
                            &[&status.to_string(), &reason.unwrap_or_default()],
                        ));
                    }
                },
                Err(error) if error.is_unreachable() => {
                    if again {
                        return Err(Stop::Lost);
                    }
                    let text = "The device could not be reached. {0}";
                    let error = Some(self.tr(text, &[&cause(&error)]));
                    return Err(Stop::End {
                        state: TransferState::Failed,
                        error,
                        retry: true,
                    });
                }
                Err(error) => return failed(cause(&error)),
            }
        };

        // Only the files that the receiver accepted are uploaded.
        let accepted = files::describe(
            offered
                .values()
                .filter(|file| response.files.contains_key(&file.id)),
        );
        if accepted.is_empty() || accepted.len() != response.files.len() {
            return failed(self.tr("The device sent an invalid answer.", &[]));
        }
        if progress.accepted.is_none() {
            self.report_files(accepted.clone());
            progress.accepted = Some(accepted.clone());
        }
        progress.session = response.session_id;
        let session = progress.session.clone();
        let _ = self
            .internal
            .send(Internal::SendStarted {
                id: self.id.clone(),
                session: session.clone(),
            })
            .await;
        self.state(TransferState::Active);

        let mut offsets = HashMap::new();
        if progress.native {
            offsets = self.agree(&client, progress, &accepted).await?;
        }
        for file in &accepted {
            let source = progress.collection.sources[&file.id].clone();
            let offset = offsets.get(&file.id).copied().unwrap_or(0);
            let base = self.finished_bytes(progress);
            self.sent.store(base + offset, Ordering::Relaxed);
            let body = match source.stream(offset).await {
                Ok(stream) => {
                    let (sent, limiter) = (self.sent.clone(), self.limiter.clone());
                    let mut bytes = base + offset;
                    reqwest::Body::wrap_stream(stream.then(move |chunk| {
                        let (sent, limiter) = (sent.clone(), limiter.clone());
                        bytes += chunk.as_ref().map_or(0, |it| it.len() as u64);
                        async move {
                            let chunk = chunk?;
                            limiter.pass(chunk.len()).await;
                            sent.store(bytes, Ordering::Relaxed);
                            Ok::<Bytes, std::io::Error>(chunk)
                        }
                    }))
                }
                Err(error) => {
                    self.file_ended(progress, file, Some(error.to_string()))
                        .await;
                    continue;
                }
            };
            let result = client
                .upload(
                    protocol(https),
                    &host,
                    port,
                    None,
                    &session,
                    &file.id,
                    &response.files[&file.id],
                    body,
                    self.cancel.clone(),
                )
                .await;
            let error = match result {
                Ok(()) => None,
                Err(ClientError::Cancelled) => {
                    if !self.by_peer.load(Ordering::Relaxed) {
                        let _ = client.cancel(protocol(https), &host, port, &session).await;
                    }
                    return end(TransferState::Cancelled);
                }
                Err(ClientError::StatusCode(problem)) if matches!(problem.status, 403 | 500) => {
                    let state = match progress.native {
                        true => self.session_state(&client, &session).await,
                        false => String::new(),
                    };
                    match (state.as_str(), problem.status) {
                        ("interrupted", _) => return Err(Stop::Lost),
                        // The session is gone: the receiver cancelled, but its
                        // message is still on the way or got lost.
                        (_, 403) => return end(TransferState::CancelledByPeer),
                        _ => Some(cause(&ClientError::StatusCode(problem))),
                    }
                }
                Err(problem) => {
                    let readable = match &source {
                        Source::Path(path) => tokio::fs::File::open(path).await.map(|_| ()),
                        Source::Text(_) => Ok(()),
                    };
                    match readable {
                        Err(problem) => Some(problem.to_string()),
                        Ok(()) if problem.is_unreachable() => {
                            // A receiver that cancels may close the connection
                            // before its message arrives.
                            let cancelled = self.cancel.cancelled();
                            let wait = Duration::from_secs(1);
                            if tokio::time::timeout(wait, cancelled).await.is_ok() {
                                return end(TransferState::Cancelled);
                            }
                            if progress.native {
                                return Err(Stop::Lost);
                            }
                            let _ = client.cancel(protocol(https), &host, port, &session).await;
                            let text = "The connection was lost. {0}";
                            return failed(self.tr(text, &[&cause(&problem)]));
                        }
                        Ok(()) => Some(cause(&problem)),
                    }
                }
            };
            self.file_ended(progress, file, error).await;
        }
        if progress.failures > 0 {
            // The receiver may still wait for the files that were not sent.
            let _ = client.cancel(protocol(https), &host, port, &session).await;
        }
        self.result(progress)
    }

    fn result(&self, progress: &mut Progress) -> Result<(), Stop> {
        if progress.failures == 0 {
            return Ok(());
        }
        let error = progress.error.take();
        Err(Stop::End {
            state: TransferState::Failed,
            error,
            retry: false,
        })
    }

    fn finished_bytes(&self, progress: &Progress) -> u64 {
        let files = &progress.collection.files;
        progress
            .done
            .iter()
            .filter_map(|id| files.get(id))
            .map(|file| file.size)
            .sum()
    }

    async fn file_ended(&self, progress: &mut Progress, file: &File, error: Option<String>) {
        progress.done.insert(file.id.clone());
        self.sent
            .store(self.finished_bytes(progress), Ordering::Relaxed);
        match &error {
            Some(_) => {
                progress.failures += 1;
                progress.error.clone_from(&error);
            }
            None => {
                let path = match &progress.collection.sources[&file.id] {
                    Source::Path(path) => path.clone(),
                    Source::Text(_) => PathBuf::from(&file.name),
                };
                self.record(file.name.clone(), file.size, Some(path)).await;
            }
        }
        (self.emit)(Event::FileState {
            id: self.id.clone(),
            file: file.id.clone(),
            state: if error.is_none() {
                FileState::Finished
            } else {
                FileState::Failed
            },
            path: None,
            error,
        });
    }

    async fn record(&self, name: String, size: u64, path: Option<PathBuf>) {
        let device = self.device.clone();
        let _ = self
            .internal
            .send(Internal::Sent(Sent {
                incoming: false,
                device,
                name,
                size,
                path,
            }))
            .await;
    }

    // MARK: Native receivers

    async fn ask(
        &self,
        client: &LsHttpClientV2,
        path: &str,
        session: &str,
        body: Value,
    ) -> Option<Value> {
        let Address { host, port, .. } = &self.address;
        client
            .extension(host, *port, path, &[("sessionId", session)], &body)
            .await
            .ok()
    }

    /// Finds out how much of each file the receiver already has.
    async fn agree(
        &self,
        client: &LsHttpClientV2,
        progress: &Progress,
        accepted: &[File],
    ) -> Result<HashMap<String, u64>, Stop> {
        let session = &progress.session;
        let answer = tokio::select! {
            _ = self.cancel.cancelled() => return end(TransferState::Cancelled),
            answer = self.ask(client, "/resume", session, json!({})) => answer,
        };
        let Some(answer) = answer else {
            return Err(Stop::Lost);
        };
        let mut offsets = HashMap::new();
        let mut start = serde_json::Map::new();
        for file in accepted {
            let known = &answer["files"][&file.id];
            let mut offset = known["offset"].as_u64().unwrap_or(0).min(file.size);
            if offset > 0
                && let Source::Path(path) = &progress.collection.sources[&file.id]
            {
                let hash = hash_start(path.clone(), offset, &self.cancel).await;
                if self.cancel.is_cancelled() {
                    return end(TransferState::Cancelled);
                }
                if hash.as_deref() != known["sha256"].as_str() {
                    offset = 0;
                }
            } else {
                offset = 0;
            }
            offsets.insert(file.id.clone(), offset);
            let checksum = &progress.collection.files[&file.id].sha256;
            start.insert(
                file.id.clone(),
                json!({ "offset": offset, "sha256": checksum }),
            );
        }
        match self
            .ask(client, "/start", session, json!({ "files": start }))
            .await
        {
            Some(_) => Ok(offsets),
            None => Err(Stop::Lost),
        }
    }

    async fn session_state(&self, client: &LsHttpClientV2, session: &str) -> String {
        let answer = self
            .ask(client, "/session", session, json!({}))
            .await
            .unwrap_or_default();
        answer["state"].as_str().unwrap_or_default().to_string()
    }

    /// Tells the receiver that the old connection is gone. `false` while it
    /// cannot be reached.
    async fn release(&self, progress: &Progress) -> bool {
        let Ok(client) = self.client(Some(Duration::from_secs(5))) else {
            return false;
        };
        self.ask(&client, "/interrupted", &progress.session, json!({}))
            .await
            .is_some()
    }

    async fn tell_cancelled(&self, progress: &Progress) {
        if let Ok(client) = self.client(Some(Duration::from_secs(3))) {
            let Address { host, port, https } = &self.address;
            let _ = client
                .cancel(protocol(*https), host, *port, &progress.session)
                .await;
        }
    }
}

/// The hash of the first `length` bytes of a file.
async fn hash_start(path: PathBuf, length: u64, cancel: &CancellationToken) -> Option<String> {
    let (tx, rx) = mpsc::channel(4);
    let mut stream = Source::Path(path).stream(0).await.ok()?;
    tokio::spawn(async move {
        let mut left = length;
        while let Some(Ok(chunk)) = stream.next().await {
            let size = left.min(chunk.len() as u64);
            left -= size;
            if tx.send(chunk.slice(..size as usize)).await.is_err() || left == 0 {
                break;
            }
        }
    });
    sha256_file_content(FileContent::Stream(rx), cancel, |_| {})
        .await
        .ok()
}

/// The innermost reason, for display. The outer ones repeat the URL, which
/// contains the token of the session.
pub fn cause(error: &ClientError) -> String {
    let mut error: &dyn Error = error;
    while let Some(source) = error.source() {
        error = source;
    }
    error.to_string()
}

/// What a request tells about the address it went to. `None` when it tells
/// nothing, for example because the user cancelled.
fn reachability<T>(result: &Result<T, ClientError>) -> Option<Result<(), String>> {
    match result {
        Err(error) if error.is_unreachable() => Some(Err(ErrorChain(error).to_string())),
        Ok(_) | Err(ClientError::StatusCode(_) | ClientError::Reqwest(_)) => Some(Ok(())),
        Err(_) => None,
    }
}
