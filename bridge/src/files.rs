//! Turns picked items into protocol files, and received names into local paths.

use crate::protocol::{File, Item};
use crate::settings::FileKind;
use bytes::Bytes;
use localsend::model::transfer::{FileContent, FileDto, FileMetadata, FileStream};
use localsend::util::filename;
use std::collections::HashMap;
use std::path::{Component, Path, PathBuf};
use tokio::io::AsyncSeekExt;
use tokio::sync::mpsc;
use tokio_util::io::ReaderStream;
use uuid::Uuid;
use walkdir::WalkDir;

/// Longer text is sent as a file. Same limit as in the other LocalSend apps.
pub const MAX_MESSAGE_BYTES: usize = 16 * 1024;

#[derive(Clone, Debug)]
pub enum Source {
    Path(PathBuf),
    Text(Bytes),
}

impl Source {
    /// The content from `offset` on.
    pub async fn stream(&self, offset: u64) -> std::io::Result<FileStream> {
        if let (Source::Path(path), 1..) = (self, offset) {
            let mut file = tokio::fs::File::open(path).await?;
            file.seek(std::io::SeekFrom::Start(offset)).await?;
            return Ok(Box::pin(ReaderStream::with_capacity(file, 512 * 1024)));
        }
        Ok(self.content().into_stream())
    }

    pub fn content(&self) -> FileContent {
        match self {
            Source::Path(path) => FileContent::Path(path.clone()),
            Source::Text(text) => {
                let (tx, rx) = mpsc::channel(1);
                let _ = tx.try_send(text.clone());
                FileContent::Stream(rx)
            }
        }
    }
}

#[derive(Default)]
pub struct Collection {
    pub files: HashMap<String, FileDto>,
    pub sources: HashMap<String, Source>,
    /// Items that could not be read, with the reason.
    pub skipped: Vec<String>,
}

/// Lists the files of `items`. Folders are walked recursively and keep their
/// structure in the file names. Blocks on the disk.
pub fn collect(items: &[Item]) -> Collection {
    let mut collection = Collection::default();
    let single = items.len() == 1;
    for item in items {
        match item {
            Item::Path(path) => collection.add_path(path),
            Item::Text(text) => collection.add_text(text, single),
        }
    }
    collection
}

impl Collection {
    fn add_text(&mut self, text: &str, single: bool) {
        let id = Uuid::new_v4().to_string();
        let file = FileDto {
            id: id.clone(),
            file_name: text_name(text),
            size: text.len() as u64,
            file_type: "text/plain".to_string(),
            sha256: None,
            // A preview makes the receiver show the text as a message.
            preview: (single && text.len() <= MAX_MESSAGE_BYTES).then(|| text.to_string()),
            metadata: None,
        };
        let source = Source::Text(Bytes::copy_from_slice(text.as_bytes()));
        self.files.insert(id.clone(), file);
        self.sources.insert(id, source);
    }

    fn add_path(&mut self, root: &Path) {
        let root_name = root.file_name().map_or_else(
            || "unnamed".into(),
            |name| name.to_string_lossy().into_owned(),
        );
        for entry in WalkDir::new(root)
            .follow_root_links(true)
            .sort_by_file_name()
        {
            let entry = match entry {
                Ok(entry) => entry,
                Err(error) => {
                    self.skipped.push(error.to_string());
                    continue;
                }
            };
            let path = entry.path();
            // A linked root reports the link as its type.
            let is_file = entry.file_type().is_file() || (entry.depth() == 0 && path.is_file());
            if !is_file || entry.file_name() == ".DS_Store" || entry.file_name() == "desktop.ini" {
                continue;
            }
            let metadata = match std::fs::metadata(path) {
                Ok(metadata) => metadata,
                Err(error) => {
                    self.skipped.push(format!("{}: {error}", path.display()));
                    continue;
                }
            };
            let mut name = root_name.clone();
            for component in path.strip_prefix(root).unwrap_or(path).components() {
                if let Component::Normal(part) = component {
                    name.push('/');
                    name.push_str(&part.to_string_lossy());
                }
            }
            let id = Uuid::new_v4().to_string();
            let file = FileDto {
                id: id.clone(),
                file_name: name,
                size: metadata.len(),
                file_type: mime_guess::from_path(path)
                    .first_or_octet_stream()
                    .to_string(),
                sha256: None,
                preview: None,
                metadata: FileMetadata::from_fs_metadata(&metadata),
            };
            self.files.insert(id.clone(), file);
            self.sources.insert(id, Source::Path(path.to_path_buf()));
        }
    }
}

/// The kind of a file, for the rules that choose its folder.
pub fn kind(mime: &str, name: &str) -> Option<FileKind> {
    let guessed;
    let mime = if mime.is_empty() || mime == "application/octet-stream" {
        guessed = mime_guess::from_path(name)
            .first_or_octet_stream()
            .to_string();
        &guessed
    } else {
        mime
    };
    let (group, format) = mime.split_once('/').unwrap_or((mime, ""));
    match group {
        "image" => return Some(FileKind::Photos),
        "video" => return Some(FileKind::Videos),
        "audio" => return Some(FileKind::Audio),
        "text" => return Some(FileKind::Documents),
        _ => {}
    }
    let any = |words: &[&str]| words.iter().any(|word| format.contains(word));
    if any(&["zip", "tar", "7z", "rar", "compressed"]) {
        Some(FileKind::Archives)
    } else if any(&[
        "pdf",
        "document",
        "msword",
        "ms-excel",
        "ms-powerpoint",
        "rtf",
        "epub",
    ]) {
        Some(FileKind::Documents)
    } else {
        None
    }
}

/// A sender chosen name as the name of one folder.
pub fn folder_name(name: &str) -> String {
    // Windows sanitizes dot-only names to "_", before the common fallback below.
    if name.trim_matches('.').is_empty() {
        return "untitled".to_string();
    }
    let name = filename::sanitize(&name.replace(['/', '\\'], "-"), filename::Rules::current());
    if name.trim_matches('.').is_empty() {
        "untitled".to_string()
    } else {
        name
    }
}

/// The files as shown in the app, sorted by name.
pub fn describe<'a>(files: impl IntoIterator<Item = &'a FileDto>) -> Vec<File> {
    let mut files: Vec<File> = files
        .into_iter()
        .map(|file| File {
            id: file.id.clone(),
            name: printable(&file.file_name),
            size: file.size,
            mime: file.file_type.clone(),
        })
        .collect();
    files.sort_by_cached_key(|file| (file.name.to_lowercase(), file.id.clone()));
    files
}

/// A file name for a text: its first words, without what Windows forbids.
fn text_name(text: &str) -> String {
    let words = text
        .split(|c: char| c.is_whitespace() || c.is_control() || r#"/\:*?"<>|"#.contains(c))
        .filter(|word| !word.is_empty());
    let mut name = String::new();
    for word in words {
        if !name.is_empty() {
            name.push(' ');
        }
        name.extend(word.chars().take(40));
        if name.chars().count() >= 30 {
            break;
        }
    }
    let name = printable(&name);
    let name = name.trim_matches(['.', ' ']);
    match name.is_empty() {
        true => "Text.txt".to_string(),
        false => format!("{name}.txt"),
    }
}

/// Text of a peer for a single line: without control characters and without
/// the marks that reverse the reading direction, which can disguise a file type.
pub fn printable(text: &str) -> String {
    text.chars()
        .filter(|c| {
            !c.is_control()
                && !matches!(c, '\u{202a}'..='\u{202e}' | '\u{2066}'..='\u{2069}' | '\u{200e}' | '\u{200f}')
        })
        .collect()
}

/// The text of a request that only carries a message.
pub fn message(files: &HashMap<String, FileDto>) -> Option<&str> {
    let mut all = files.values();
    let (Some(file), None) = (all.next(), all.next()) else {
        return None;
    };
    let text = file.file_type == "text" || file.file_type.starts_with("text/");
    file.preview.as_deref().filter(|preview| {
        text && file.size <= MAX_MESSAGE_BYTES as u64 && preview.len() <= MAX_MESSAGE_BYTES
    })
}

/// Creates an empty file for a received `name` in `folder`, numbering the name
/// when it is taken, so that two uploads never share a path.
///
/// `name` is untrusted. Its folders are kept, but every part is sanitized and
/// `..` is dropped, so the path cannot leave `folder`.
pub fn reserve(folder: &Path, name: &str) -> std::io::Result<PathBuf> {
    let mut parts: Vec<String> = name
        .split(['/', '\\'])
        .filter(|part| !part.is_empty() && *part != "." && *part != "..")
        .map(|part| filename::sanitize(part, filename::Rules::current()))
        .collect();
    let name = parts.pop().unwrap_or_else(|| "untitled".to_string());

    let mut folder = folder.to_path_buf();
    for part in parts {
        folder.push(part);
        match std::fs::create_dir(&folder) {
            // A link could lead out of the destination.
            Err(error)
                if error.kind() != std::io::ErrorKind::AlreadyExists
                    || !std::fs::symlink_metadata(&folder)?.is_dir() =>
            {
                return Err(error);
            }
            _ => {}
        }
    }

    let (stem, extension) = match name.rsplit_once('.') {
        Some((stem, extension)) if !stem.is_empty() => (stem, format!(".{extension}")),
        _ => (name.as_str(), String::new()),
    };
    let mut path = folder.join(&name);
    let mut number = 0;
    loop {
        match std::fs::File::create_new(&path) {
            Err(error) if error.kind() == std::io::ErrorKind::AlreadyExists => {
                number += 1;
                path = folder.join(format!("{stem} ({number}){extension}"));
            }
            result => return result.map(|_| path),
        }
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    fn folder() -> PathBuf {
        let folder = std::env::temp_dir().join(format!("localsend-{}", Uuid::new_v4()));
        std::fs::create_dir(&folder).unwrap();
        folder
    }

    #[test]
    fn received_names_stay_in_the_destination() {
        let folder = folder();
        for (name, expected) in [
            ("a.txt", "a.txt"),
            ("a.txt", "a (1).txt"),
            ("trip/day 1/a.txt", "trip/day 1/a.txt"),
            ("trip/day 1/a.txt", "trip/day 1/a (1).txt"),
            ("../../b.txt", "b.txt"),
            ("/etc/c", "etc/c"),
            ("..\\d", "d"),
            ("..", "untitled"),
        ] {
            assert_eq!(
                reserve(&folder, name).unwrap(),
                folder.join(expected),
                "{name}"
            );
        }
        std::fs::remove_dir_all(folder).unwrap();
    }

    #[test]
    #[cfg(unix)]
    fn received_folders_do_not_follow_links() {
        let folder = folder();
        std::os::unix::fs::symlink("/tmp", folder.join("link")).unwrap();
        assert!(reserve(&folder, "link/a.txt").is_err());
        std::fs::remove_dir_all(folder).unwrap();
    }

    #[test]
    fn folders_keep_their_structure() {
        let folder = folder();
        std::fs::create_dir_all(folder.join("trip/day")).unwrap();
        std::fs::write(folder.join("trip/day/a.txt"), "a").unwrap();
        std::fs::write(folder.join("trip/.DS_Store"), "").unwrap();
        std::fs::write(folder.join("b.txt"), "bb").unwrap();
        let collection = collect(&[
            Item::Path(folder.join("trip")),
            Item::Path(folder.join("b.txt")),
            Item::Path(folder.join("missing")),
        ]);
        let names: Vec<_> = describe(collection.files.values())
            .into_iter()
            .map(|file| (file.name, file.size))
            .collect();
        assert_eq!(names, [("b.txt".into(), 2), ("trip/day/a.txt".into(), 1)]);
        assert_eq!(collection.skipped.len(), 1);
        std::fs::remove_dir_all(folder).unwrap();
    }

    #[test]
    fn texts_are_named_after_their_first_words() {
        assert_eq!(text_name(" Hello from\na link "), "Hello from a link.txt");
        assert_eq!(text_name("https://a.b/c?d"), "https a.b c d.txt");
        assert_eq!(text_name("../.."), "Text.txt");
        assert_eq!(
            text_name(&"é".repeat(99)),
            format!("{}.txt", "é".repeat(40))
        );
    }

    #[test]
    fn a_single_short_text_is_a_message() {
        let text = |length| Item::Text("a".repeat(length));
        assert!(message(&collect(&[text(5)]).files).is_some());
        assert!(message(&collect(&[text(MAX_MESSAGE_BYTES + 1)]).files).is_none());
        assert!(message(&collect(&[text(5), text(5)]).files).is_none());
    }

    #[test]
    fn files_have_a_kind() {
        for (mime, name, expected) in [
            ("image/heic", "a", Some(FileKind::Photos)),
            ("application/octet-stream", "a.MOV", Some(FileKind::Videos)),
            (
                "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
                "",
                Some(FileKind::Documents),
            ),
            ("application/zip", "", Some(FileKind::Archives)),
            ("", "a.unknown", None),
        ] {
            assert_eq!(kind(mime, name), expected, "{mime} {name}");
        }
        assert_eq!(folder_name("../a/b"), "..-a-b");
        assert_eq!(folder_name(".."), "untitled");
    }

    #[test]
    fn names_cannot_disguise_their_type() {
        assert_eq!(printable("photo\u{202e}gpj.app\n"), "photogpj.app");
    }
}
