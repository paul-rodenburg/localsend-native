//! The languages in `translations/` and the release notes in `versions.md`,
//! which both apps share.
//!
//! The English text is the key. Values are numbered: `"Send {0} files"`.

use serde::Serialize;
use std::collections::{BTreeMap, HashMap};
use std::sync::OnceLock;

mod files {
    include!(concat!(env!("OUT_DIR"), "/translations.rs"));
}

type Table = HashMap<String, String>;

/// The apps offer a language when at least this much of it is translated, so
/// that nobody gets an app that is mostly in English.
pub const COMPLETE_PERCENT: usize = 90;

fn tables() -> &'static BTreeMap<&'static str, Table> {
    static TABLES: OnceLock<BTreeMap<&str, Table>> = OnceLock::new();
    TABLES.get_or_init(|| {
        files::FILES
            .iter()
            .map(|(language, json)| (*language, serde_json::from_str(json).unwrap_or_default()))
            .collect()
    })
}

/// Finds the table for a language tag such as `pt-PT`, `zh-Hans-NL` or `de-CH`.
fn table(language: &str) -> Option<&'static Table> {
    let tables = tables();
    let mut tag = language.replace('_', "-");
    // The files use regions for Chinese, the systems use scripts.
    for (script, region) in [
        ("zh-Hans", "zh-CN"),
        ("zh-Hant-HK", "zh-HK"),
        ("zh-Hant", "zh-TW"),
    ] {
        if tag.starts_with(script) {
            tag = region.to_string();
            break;
        }
    }
    loop {
        if let Some(table) = tables.get(tag.as_str()) {
            return Some(table);
        }
        match tag.rfind('-') {
            Some(end) => tag.truncate(end),
            // `pt` or `es` alone means the first regional file.
            None => {
                let prefix = format!("{tag}-");
                return tables
                    .iter()
                    .find(|(name, _)| name.starts_with(&prefix))
                    .map(|(_, it)| it);
            }
        }
    }
}

#[derive(Debug, Serialize)]
#[serde(rename_all = "camelCase")]
pub struct Language {
    pub code: &'static str,
    /// How much of the text is translated, from 0 to 100.
    pub percent: usize,
}

fn percent(table: &Table) -> usize {
    table.len() * 100 / tables().get("en").map_or(1, HashMap::len).max(1)
}

/// The table for a language tag, if it is complete enough.
fn complete(language: &str) -> Option<&'static Table> {
    table(language).filter(|it| percent(it) >= COMPLETE_PERCENT)
}

/// The languages that an app can offer.
pub fn languages() -> Vec<Language> {
    tables()
        .iter()
        .map(|(code, table)| Language {
            code,
            percent: percent(table),
        })
        .filter(|it| it.percent >= COMPLETE_PERCENT)
        .collect()
}

/// All texts of one language. Missing ones are in English.
///
/// Both apps use the same keys, so a text for Windows can be about "this Mac".
pub fn translations(language: &str, platform: &str) -> Table {
    let mut all = tables().get("en").cloned().unwrap_or_default();
    if let Some(table) = complete(language) {
        all.extend(table.iter().map(|(key, text)| (key.clone(), text.clone())));
    }
    if platform == "Windows" {
        let name = match language.split(['-', '_']).next() {
            Some("nl") => "pc",
            _ => "PC",
        };
        for (key, text) in &mut all {
            // Some texts are about both systems.
            if !["PC", "Windows", "macOS"].iter().any(|it| key.contains(it)) {
                *text = text.replace("Mac", name);
            }
        }
    }
    all
}

/// Translates a text of the bridge itself.
pub fn tr(language: &str, text: &str, values: &[&str]) -> String {
    let text = complete(language)
        .and_then(|it| it.get(text))
        .map_or(text, String::as_str);
    let mut result = String::with_capacity(text.len());
    let mut rest = text;
    while let Some(start) = rest.find('{') {
        result.push_str(&rest[..start]);
        rest = &rest[start..];
        let value = rest.get(1..2).and_then(|it| it.parse::<usize>().ok());
        match value
            .filter(|_| rest[2..].starts_with('}'))
            .and_then(|it| values.get(it))
        {
            Some(value) => {
                result.push_str(value);
                rest = &rest[3..];
            }
            None => {
                result.push('{');
                rest = &rest[1..];
            }
        }
    }
    result + rest
}

#[derive(Debug, PartialEq, Serialize)]
#[serde(rename_all = "camelCase")]
pub struct VersionNotes {
    pub version: String,
    pub markdown: String,
}

/// The version of a heading such as `## 1.2`.
pub fn version(line: &str) -> Option<&str> {
    let version = line.strip_prefix("## ")?.trim();
    let parts = version.split('.').collect::<Vec<_>>();
    let numbers = parts
        .iter()
        .all(|it| !it.is_empty() && it.bytes().all(|b| b.is_ascii_digit()));
    ((2..=3).contains(&parts.len()) && numbers).then_some(version)
}

/// Splits `versions.md` into versions, newest first. The text directly below a
/// version is for both apps, `### macOS` and `### Windows` are for one of them.
pub fn release_notes(markdown: &str, platform: &str) -> Vec<VersionNotes> {
    let mut result: Vec<VersionNotes> = Vec::new();
    let mut reading = true;
    for line in markdown.lines() {
        if let Some(version) = version(line) {
            result.push(VersionNotes {
                version: version.to_string(),
                markdown: String::new(),
            });
            reading = true;
            continue;
        }
        let Some(current) = result.last_mut() else {
            continue;
        };
        if let Some(heading) = line.strip_prefix("### ") {
            let heading = heading.trim();
            let own = heading.eq_ignore_ascii_case(platform);
            reading = own
                || !["macOS", "Windows"]
                    .iter()
                    .any(|it| heading.eq_ignore_ascii_case(it));
            // The reader knows which app this is.
            if own {
                continue;
            }
        }
        if reading {
            current.markdown.push_str(line);
            current.markdown.push('\n');
        }
    }
    for notes in &mut result {
        let mut text = notes.markdown.trim().to_string();
        while text.contains("\n\n\n") {
            text = text.replace("\n\n\n", "\n\n");
        }
        notes.markdown = text;
    }
    // A version for the other app only.
    result.retain(|notes| !notes.markdown.is_empty());
    result
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn values_are_filled_in() {
        assert_eq!(
            tr("en", "{1} of {0}, {2} {x", &["10", "{0}"]),
            "{0} of 10, {2} {x"
        );
    }

    #[test]
    fn languages_are_found_by_system_tags() {
        for (tag, expected) in [
            ("nl-NL", "nl"),
            ("zh-Hans-NL", "zh-CN"),
            ("pt", "pt-BR"),
            ("zh_TW", "zh-TW"),
        ] {
            assert!(
                std::ptr::eq(table(tag).unwrap(), &tables()[expected]),
                "{tag}"
            );
        }
        assert!(table("xx").is_none());
    }

    /// Every translation has the values of its English text, and no text that the apps do not use.
    #[test]
    fn translations_are_valid() {
        for (language, json) in files::FILES {
            let table: Table = serde_json::from_str(json).expect(language);
            for (key, text) in table {
                assert!(
                    tables()["en"].contains_key(&key),
                    "{language}: {key:?} is not in en.json"
                );
                for value in 0..5 {
                    let value = format!("{{{value}}}");
                    assert_eq!(
                        key.contains(&value),
                        text.contains(&value),
                        "{language}: {key:?}"
                    );
                }
            }
        }
    }

    #[test]
    fn windows_texts_are_about_a_pc() {
        let text = |language, platform, key: &str| translations(language, platform)[key].clone();
        let key = "Who can find this Mac";
        assert_eq!(text("en", "macOS", key), key);
        assert_eq!(text("en", "Windows", key), "Who can find this PC");
        assert_eq!(text("nl", "Windows", key), "Wie deze pc kan vinden");
        let both = "Scan a code on another Mac or PC with this version of LocalSend.";
        assert_eq!(text("en", "Windows", both), both);
    }

    #[test]
    fn notes_are_split_by_platform() {
        let markdown = "# Title\n\n## 1.1\n\n- Both\n\n### Windows\n\n- Win\n\n### macOS\n\n- Mac\n\n## 1.0.1\n\n### Windows\n\n- Only\n\n## 1.0\n\n- First\n";
        let notes = |platform| {
            release_notes(markdown, platform)
                .into_iter()
                .map(|it| (it.version, it.markdown))
                .collect::<Vec<_>>()
        };
        let own = |list: &[(&str, &str)]| {
            list.iter()
                .map(|(a, b)| (a.to_string(), b.to_string()))
                .collect::<Vec<_>>()
        };
        assert_eq!(
            notes("macOS"),
            own(&[("1.1", "- Both\n\n- Mac"), ("1.0", "- First")])
        );
        assert_eq!(
            notes("Windows"),
            own(&[
                ("1.1", "- Both\n\n- Win"),
                ("1.0.1", "- Only"),
                ("1.0", "- First")
            ])
        );
    }
}
