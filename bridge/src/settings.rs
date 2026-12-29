//! Everything that both apps remember: settings, devices, history and
//! statistics. An app only stores what belongs to its system, such as whether
//! there is a menu bar icon.

use crate::protocol::{Address, Device, Item};
use serde::de::DeserializeOwned;
use serde::{Deserialize, Serialize};
use std::collections::BTreeMap;
use std::path::{Path, PathBuf};

pub const DEFAULT_PORT: u16 = localsend::multicast::DEFAULT_PORT;

/// The name that other devices see.
#[derive(Clone, Copy, Debug, Default, Deserialize, PartialEq, Serialize)]
#[serde(rename_all = "camelCase")]
pub enum NameSource {
    #[default]
    Computer,
    Custom,
    Random,
}

/// Whose files are saved without asking.
#[derive(Clone, Copy, Debug, Default, Deserialize, PartialEq, Serialize)]
#[serde(rename_all = "camelCase")]
pub enum Accept {
    #[default]
    Off,
    Favorites,
    Everyone,
}

#[derive(Clone, Copy, Debug, Default, Deserialize, PartialEq, Serialize)]
#[serde(rename_all = "camelCase")]
pub enum Visibility {
    #[default]
    Everyone,
    Favorites,
    /// No device finds this one, and requests are declined.
    Hidden,
}

#[derive(Clone, Copy, Debug, Deserialize, PartialEq, Serialize)]
#[serde(rename_all = "camelCase")]
pub enum FileKind {
    Photos,
    Videos,
    Audio,
    Documents,
    Archives,
}

#[derive(Clone, Debug, Deserialize, PartialEq, Serialize)]
#[serde(rename_all = "camelCase")]
pub struct FolderRule {
    pub kind: FileKind,
    pub folder: PathBuf,
}

#[derive(Clone, Debug, Deserialize, PartialEq, Serialize)]
#[serde(rename_all = "camelCase")]
pub struct NetworkRule {
    /// Identifies the network. The app chooses how, for example by its router.
    pub id: String,
    pub name: String,
    pub visibility: Visibility,
}

/// New files in the folder are sent to the device.
#[derive(Clone, Debug, Deserialize, PartialEq, Serialize)]
#[serde(rename_all = "camelCase")]
pub struct Watch {
    pub folder: PathBuf,
    pub fingerprint: String,
}

#[derive(Clone, Debug, Deserialize, PartialEq, Serialize)]
#[serde(default, rename_all = "camelCase")]
pub struct Settings {
    pub name_source: NameSource,
    pub custom_name: String,
    pub random_name: String,
    pub port: u16,
    pub encryption: bool,
    pub require_pin: bool,
    pub pin: String,
    pub verify_checksums: bool,
    pub create_checksums: bool,
    /// How long devices get to answer, in milliseconds.
    pub discovery_timeout: u64,
    /// Never uses anything that the original LocalSend app does not have.
    pub compatibility: bool,
    pub accept: Accept,
    /// `None` is the Downloads folder.
    pub destination: Option<PathBuf>,
    /// Gives every sender a folder in the destination.
    pub sender_folders: bool,
    pub folder_rules: Vec<FolderRule>,
    pub keep_history: bool,
    pub visibility: Visibility,
    pub network_rules: Vec<NetworkRule>,
    /// The visibility on networks without a rule. `None` uses `visibility`.
    pub new_networks: Option<Visibility>,
    /// Converts HEIC photos to JPEG before sending.
    pub convert_photos: bool,
    /// In kilobytes per second, 0 is unlimited.
    pub speed_limit: u64,
    pub watch: Option<Watch>,
    /// Shares the clipboard with paired devices.
    pub share_clipboard: bool,
}

impl Default for Settings {
    fn default() -> Self {
        Self {
            name_source: NameSource::Computer,
            custom_name: String::new(),
            random_name: String::new(),
            port: DEFAULT_PORT,
            encryption: true,
            require_pin: false,
            pin: String::new(),
            verify_checksums: true,
            create_checksums: false,
            discovery_timeout: 500,
            compatibility: false,
            accept: Accept::Off,
            destination: None,
            sender_folders: false,
            folder_rules: Vec::new(),
            keep_history: true,
            visibility: Visibility::Everyone,
            network_rules: Vec::new(),
            new_networks: None,
            convert_photos: false,
            speed_limit: 0,
            watch: None,
            share_clipboard: false,
        }
    }
}

impl Settings {
    pub fn alias(&self, computer: &str) -> String {
        let name = match self.name_source {
            NameSource::Computer => computer,
            NameSource::Custom => self.custom_name.trim(),
            NameSource::Random => &self.random_name,
        };
        if name.is_empty() { computer } else { name }.to_string()
    }

    /// The PIN that senders must provide.
    pub fn active_pin(&self) -> Option<String> {
        (self.require_pin && !self.pin.is_empty()).then(|| self.pin.clone())
    }

    /// Repairs values that would keep the engine from working.
    pub fn repair(&mut self) {
        if self.port < 1024 {
            self.port = DEFAULT_PORT;
        }
        self.discovery_timeout = self.discovery_timeout.clamp(100, 30_000);
        if self.name_source == NameSource::Random && self.random_name.is_empty() {
            self.random_name = random_name(&self.random_name);
        }
    }
}

/// What the user decided about a device.
#[derive(Clone, Debug, Default, Deserialize, PartialEq, Serialize)]
#[serde(default, rename_all = "camelCase")]
pub struct KnownDevice {
    pub fingerprint: String,
    /// The name and address the device had last.
    pub alias: String,
    pub model: Option<String>,
    pub kind: String,
    pub address: Option<Address>,
    pub favorite: bool,
    pub blocked: bool,
    /// One of the user's own devices. Both sides confirmed it with a code.
    pub paired: bool,
    pub nickname: String,
    /// The name of a symbol that both apps know, see the README.
    pub icon: String,
    /// `None` follows [`Settings::accept`].
    pub accept: Option<bool>,
    pub folder: Option<PathBuf>,
}

impl KnownDevice {
    /// Whether anything is worth remembering.
    pub fn is_empty(&self) -> bool {
        !self.favorite
            && !self.blocked
            && !self.paired
            && self.nickname.is_empty()
            && self.icon.is_empty()
            && self.accept.is_none()
            && self.folder.is_none()
    }
}

#[derive(Clone, Debug, Deserialize, PartialEq, Serialize)]
#[serde(rename_all = "camelCase")]
pub struct HistoryEntry {
    pub id: String,
    /// Milliseconds since 1970.
    pub date: u64,
    pub incoming: bool,
    pub name: String,
    pub device: String,
    pub fingerprint: String,
    pub size: u64,
    /// `None` for a message, whose text is the name.
    pub path: Option<PathBuf>,
}

#[derive(Clone, Copy, Debug, Default, Deserialize, PartialEq, Serialize)]
#[serde(default, rename_all = "camelCase")]
pub struct Amount {
    pub sent: u64,
    pub received: u64,
    pub sent_files: u64,
    pub received_files: u64,
}

impl Amount {
    pub fn add(&mut self, incoming: bool, bytes: u64) {
        let (total, files) = match incoming {
            true => (&mut self.received, &mut self.received_files),
            false => (&mut self.sent, &mut self.sent_files),
        };
        *total += bytes;
        *files += 1;
    }
}

#[derive(Clone, Debug, Default, Deserialize, PartialEq, Serialize)]
#[serde(default, rename_all = "camelCase")]
pub struct DeviceAmount {
    pub name: String,
    #[serde(flatten)]
    pub amount: Amount,
}

#[derive(Clone, Debug, Default, Deserialize, PartialEq, Serialize)]
#[serde(default, rename_all = "camelCase")]
pub struct Statistics {
    pub total: Amount,
    /// By date, such as `2026-12-29`.
    pub days: BTreeMap<String, Amount>,
    /// By fingerprint.
    pub devices: BTreeMap<String, DeviceAmount>,
}

impl Statistics {
    pub fn add(&mut self, day: String, fingerprint: &str, name: &str, incoming: bool, bytes: u64) {
        self.total.add(incoming, bytes);
        self.days.entry(day).or_default().add(incoming, bytes);
        while self.days.len() > 366 {
            self.days.pop_first();
        }
        let device = self.devices.entry(fingerprint.to_string()).or_default();
        device.name = name.to_string();
        device.amount.add(incoming, bytes);
    }
}

/// Files that wait until their device is nearby.
#[derive(Clone, Debug, Deserialize, Serialize)]
#[serde(rename_all = "camelCase")]
pub struct Queued {
    pub id: String,
    pub device: Device,
    pub items: Vec<Item>,
}

/// The files in the watched folder that were handled, with their size and date.
pub type Seen = BTreeMap<PathBuf, (u64, u64)>;

#[derive(Clone, Debug, Default, Deserialize, Serialize)]
#[serde(default, rename_all = "camelCase")]
pub struct Watched {
    pub folder: PathBuf,
    pub files: Seen,
}

/// The part of a backup that both apps can read.
#[derive(Debug, Deserialize, Serialize)]
#[serde(rename_all = "camelCase")]
pub struct Backup {
    pub localsend_backup: u32,
    pub settings: Settings,
    pub devices: Vec<KnownDevice>,
    /// Settings of the app itself, by platform.
    #[serde(default)]
    pub apps: BTreeMap<String, serde_json::Value>,
}

/// Reads a file of the data folder. A damaged one is kept for inspection.
pub fn load<T: DeserializeOwned + Default>(folder: &Path, name: &str) -> T {
    let path = folder.join(name);
    let Ok(text) = std::fs::read(&path) else {
        return T::default();
    };
    serde_json::from_slice(&text).unwrap_or_else(|_| {
        let _ = std::fs::rename(&path, folder.join(format!("{name}.damaged")));
        T::default()
    })
}

/// Replaces a file in one step, so that a crash never leaves half of it.
pub fn save<T: Serialize>(folder: &Path, name: &str, value: &T) -> std::io::Result<()> {
    std::fs::create_dir_all(folder)?;
    let temporary = folder.join(format!("{name}.new"));
    std::fs::write(&temporary, serde_json::to_vec_pretty(value)?)?;
    std::fs::rename(temporary, folder.join(name))
}

/// The date of a moment, `offset` minutes from UTC.
pub fn day(milliseconds: u64, offset: i64) -> String {
    let days = (milliseconds as i64 / 60_000 + offset).div_euclid(1440);
    // Howard Hinnant's `civil_from_days`.
    let z = days + 719_468;
    let era = z.div_euclid(146_097);
    let doe = z.rem_euclid(146_097);
    let yoe = (doe - doe / 1460 + doe / 36_524 - doe / 146_096) / 365;
    let doy = doe - (365 * yoe + yoe / 4 - yoe / 100);
    let mp = (5 * doy + 2) / 153;
    let month = if mp < 10 { mp + 3 } else { mp - 9 };
    let year = yoe + era * 400 + i64::from(month <= 2);
    format!("{year:04}-{month:02}-{:02}", doy - (153 * mp + 2) / 5 + 1)
}

/// The words of the other LocalSend apps (`aliasGenerator` in app/assets/i18n/en.json).
const ADJECTIVES: &str = "Adorable Beautiful Big Bright Clean Clever Cool Cute Cunning Determined Energetic Efficient Fantastic Fast Fine Fresh Good Gorgeous Great Handsome Hot Kind Lovely Mystic Neat Nice Patient Pretty Powerful Rich Secret Smart Solid Special Strategic Strong Tidy Wise";
const FRUITS: &str = "Apple Avocado Banana Blackberry Blueberry Broccoli Carrot Cherry Coconut Grape Lemon Lettuce Mango Melon Mushroom Onion Orange Papaya Peach Pear Pineapple Potato Pumpkin Raspberry Strawberry Tomato";

/// Another name than `previous`.
pub fn random_name(previous: &str) -> String {
    let pick = |words: &str| {
        let words: Vec<_> = words.split(' ').collect();
        words[uuid::Uuid::new_v4().as_u128() as usize % words.len()].to_string()
    };
    loop {
        let name = format!("{} {}", pick(ADJECTIVES), pick(FRUITS));
        if name != previous {
            return name;
        }
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn days_follow_the_local_time() {
        assert_eq!(day(0, 0), "1970-01-01");
        assert_eq!(day(0, -60), "1969-12-31");
        // 2028-02-29 23:30 UTC
        assert_eq!(day(1_835_479_800_000, 0), "2028-02-29");
        assert_eq!(day(1_835_479_800_000, 60), "2028-03-01");
    }

    #[test]
    fn missing_settings_get_their_default() {
        let settings: Settings =
            serde_json::from_str(r#"{"port": 80, "nameSource": "random"}"#).unwrap();
        let mut repaired = settings.clone();
        repaired.repair();
        assert!(settings.encryption);
        assert_eq!(repaired.port, DEFAULT_PORT);
        assert_eq!(repaired.alias("Mac").split(' ').count(), 2);
    }
}
