//! The JSON messages exchanged with the app. `macos/Sources/Engine.swift`
//! mirrors them, and `messages.json` has an example of each one.

use crate::settings::{HistoryEntry, KnownDevice, Settings, Statistics, Visibility};
use serde::{Deserialize, Serialize};
use std::path::PathBuf;

/// What the app knows about the system.
#[derive(Clone, Debug, Deserialize, PartialEq, Serialize)]
#[serde(rename_all = "camelCase")]
pub struct Platform {
    /// `macOS` or `Windows`.
    pub name: String,
    pub computer_name: String,
    /// Holds the certificate that identifies this device, and all settings.
    pub data_folder: PathBuf,
    pub downloads: PathBuf,
    /// The language of the app, such as `nl` or `zh-Hans`.
    pub language: String,
    /// Minutes that the local time is ahead of UTC.
    pub utc_offset: i64,
}

#[derive(Clone, Debug, Deserialize, PartialEq, Eq, Hash, Serialize)]
#[serde(rename_all = "camelCase")]
pub struct Address {
    pub host: String,
    pub port: u16,
    pub https: bool,
}

#[derive(Clone, Debug, Deserialize, PartialEq, Serialize)]
#[serde(rename_all = "camelCase")]
pub struct NetworkName {
    pub id: String,
    pub name: String,
}

#[derive(Debug, Deserialize, Serialize)]
#[serde(
    tag = "command",
    rename_all = "camelCase",
    rename_all_fields = "camelCase"
)]
pub enum Command {
    /// The first command. Loads the settings and starts the network. Later
    /// calls report changes, such as a new name of the computer.
    Start {
        platform: Platform,
    },
    /// Replaces the settings.
    Settings {
        settings: Settings,
    },
    /// Chooses another random name.
    RandomName,
    /// Remembers what the user decided about a device, or forgets it when
    /// nothing is left to remember.
    SetDevice {
        device: KnownDevice,
    },
    /// The network that the computer is connected to.
    Network {
        network: Option<NetworkName>,
    },
    /// Rebinds all sockets, e.g. after the network changed.
    Restart,
    /// Looks for devices. `scan` probes the whole subnet when nothing answers.
    Refresh {
        scan: bool,
    },
    /// Looks for a device at one address.
    Probe {
        address: Address,
    },
    /// Answers an [`Event::Request`] with the accepted files. `None` declines.
    Answer {
        id: String,
        files: Option<Vec<String>>,
    },
    /// Answers an [`Event::DownloadRequest`].
    AnswerDownload {
        id: String,
        accept: bool,
    },
    /// Sends to a device, or waits until it is nearby. The app chooses the ID.
    Send {
        id: String,
        fingerprint: String,
        items: Vec<Item>,
    },
    /// Provides the PIN that the receiver of a transfer asks for.
    Pin {
        id: String,
        pin: String,
    },
    Cancel {
        id: String,
    },
    /// Answers an [`Event::Convert`]. `None` sends the original.
    Converted {
        id: String,
        path: Option<PathBuf>,
    },
    /// Offers files to browsers.
    ShareLink {
        items: Vec<Item>,
        pin: Option<String>,
        encryption: bool,
    },
    /// Lets browsers upload files.
    ReceiveLink {
        encryption: bool,
    },
    StopLink,
    /// Starts or stops showing a code to pair with.
    ShowPairing {
        active: bool,
    },
    /// Pairs with the device that shows this code.
    Pair {
        code: String,
    },
    /// The user copied a text.
    Clipboard {
        text: String,
    },
    RemoveHistory {
        ids: Vec<String>,
    },
    ClearHistory,
    ResetStatistics,
    /// Writes all settings to a file, with those of the app itself.
    Backup {
        path: PathBuf,
        app: serde_json::Value,
    },
    Restore {
        path: PathBuf,
    },
    /// Finds out why devices do not see each other. The address is of a
    /// device that should be there.
    Check {
        address: Option<Address>,
    },
}

#[derive(Clone, Debug, Deserialize, Serialize)]
#[serde(rename_all = "camelCase")]
pub enum Item {
    Path(PathBuf),
    Text(String),
}

#[derive(Clone, Copy, Debug, Deserialize, PartialEq, Serialize)]
#[serde(rename_all = "camelCase")]
pub enum LinkKind {
    Share,
    Receive,
}

#[derive(Clone, Copy, Debug, Deserialize, PartialEq, Serialize)]
#[serde(rename_all = "camelCase")]
pub enum TransferState {
    /// The device is not nearby. Sending starts when it is.
    Queued,
    /// Files are being listed, converted or hashed.
    Preparing,
    /// The receiver has to accept.
    Waiting,
    /// The receiver asks for a PIN.
    Pin,
    /// The PIN was wrong.
    PinInvalid,
    Active,
    /// The connection was lost. The transfer continues when it is back.
    Interrupted,
    Finished,
    /// Some or all files failed.
    Failed,
    Declined,
    /// The receiver handles another transfer.
    Busy,
    Cancelled,
    CancelledByPeer,
}

#[derive(Clone, Copy, Debug, Deserialize, PartialEq, Serialize)]
#[serde(rename_all = "camelCase")]
pub enum FileState {
    Finished,
    Failed,
}

#[derive(Clone, Debug, Deserialize, PartialEq, Serialize)]
#[serde(rename_all = "camelCase")]
pub struct Device {
    pub fingerprint: String,
    /// The nickname, or else the alias.
    pub name: String,
    /// How the device calls itself.
    pub alias: String,
    pub model: Option<String>,
    pub kind: String,
    /// The icon that the user chose, or empty.
    pub icon: String,
    pub address: Option<Address>,
    pub favorite: bool,
    pub paired: bool,
    /// Favorites are listed even when they are not nearby.
    pub online: bool,
}

#[derive(Clone, Debug, Deserialize, Serialize)]
#[serde(rename_all = "camelCase")]
pub struct File {
    pub id: String,
    pub name: String,
    pub size: u64,
    pub mime: String,
}

#[derive(Clone, Copy, Debug, Deserialize, PartialEq, Serialize)]
#[serde(rename_all = "camelCase")]
pub enum Level {
    Good,
    Warning,
    Problem,
}

/// One result of [`Command::Check`].
#[derive(Clone, Debug, Deserialize, Serialize)]
#[serde(rename_all = "camelCase")]
pub struct Finding {
    pub level: Level,
    pub title: String,
    pub advice: String,
}

#[derive(Clone, Debug, Deserialize, Serialize)]
#[serde(
    tag = "event",
    rename_all = "camelCase",
    rename_all_fields = "camelCase"
)]
pub enum Event {
    /// The settings were loaded, or changed by something else than the app.
    Settings {
        settings: Settings,
    },
    KnownDevices {
        devices: Vec<KnownDevice>,
    },
    History {
        entries: Vec<HistoryEntry>,
    },
    Statistics {
        statistics: Statistics,
    },
    /// The visibility on the current network.
    Visibility {
        visibility: Visibility,
        network: Option<NetworkName>,
    },
    /// The network started, or `error` tells why it could not.
    Status {
        port: u16,
        fingerprint: String,
        addresses: Vec<String>,
        encryption: bool,
        link: Option<LinkKind>,
        links: Vec<String>,
        error: Option<String>,
        /// The port belongs to another program, often another LocalSend.
        port_in_use: bool,
        multicast: bool,
    },
    Devices {
        devices: Vec<Device>,
    },
    Searching {
        active: bool,
    },
    /// The result of a [`Command::Probe`].
    Probed {
        host: String,
        found: bool,
    },
    /// A device wants to send files, or sent a message, which needs no answer.
    Request {
        id: String,
        device: Device,
        /// Whether a certificate proves the fingerprint.
        verified: bool,
        files: Vec<File>,
        message: Option<String>,
        /// Where the files go, unless a rule for their kind applies.
        folder: PathBuf,
    },
    /// The sender withdrew its request.
    RequestEnded {
        id: String,
    },
    /// A browser wants to download the shared files.
    DownloadRequest {
        id: String,
        host: String,
        browser: Option<String>,
    },
    Downloading {
        host: String,
        name: String,
    },
    /// A transfer started, or its files became known.
    Transfer {
        id: String,
        incoming: bool,
        device: Device,
        files: Vec<File>,
    },
    State {
        id: String,
        state: TransferState,
        error: Option<String>,
    },
    /// `speed` is in bytes per second.
    Progress {
        id: String,
        bytes: u64,
        speed: u64,
    },
    FileState {
        id: String,
        file: String,
        state: FileState,
        path: Option<PathBuf>,
        error: Option<String>,
    },
    /// The app has to make a JPEG of this photo, see [`Command::Converted`].
    Convert {
        id: String,
        path: PathBuf,
    },
    /// The code to pair with, or `None` when it is no longer valid.
    Pairing {
        code: Option<String>,
    },
    Paired {
        device: Option<Device>,
        error: Option<String>,
    },
    /// A paired device shared its clipboard.
    Clipboard {
        device: Device,
        text: String,
    },
    /// The result of a [`Command::Backup`].
    BackedUp {
        error: Option<String>,
    },
    /// The result of a [`Command::Restore`], with the settings of the app.
    Restored {
        app: Option<serde_json::Value>,
        error: Option<String>,
    },
    Checked {
        findings: Vec<Finding>,
    },
    Notice {
        text: String,
    },
}
