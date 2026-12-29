//! Finds what only one of the native apps has.
//!
//! Both apps take their texts from `translations/en.json`, so a new feature of
//! one app brings a text that the other one does not use. The same goes for the
//! commands, events and settings of the bridge. `parity.json` lists the
//! differences that are intended.

use serde::Deserialize;
use serde_json::Value;
use std::collections::{BTreeMap, BTreeSet};
use std::path::{Path, PathBuf};

type Result<T> = std::result::Result<T, Box<dyn std::error::Error>>;

/// Texts with the first place that uses them.
type Texts = BTreeMap<String, String>;

const PLATFORMS: [&str; 2] = ["macOS", "Windows"];

#[derive(Deserialize)]
#[serde(deny_unknown_fields)]
struct Intended {
    /// The same thing under another name: the text on macOS, then on Windows.
    same: Vec<[String; 2]>,
    only: Vec<Only>,
}

/// A feature that makes no sense on the other platform.
#[derive(Deserialize)]
#[serde(deny_unknown_fields)]
struct Only {
    feature: String,
    platform: String,
    reason: String,
    texts: Vec<String>,
}

struct App {
    /// The code with its path from the root of the repository.
    files: Vec<(String, String)>,
    texts: Texts,
    /// Texts that the code asks for by name, so they have to be translated.
    named: Texts,
}

impl App {
    fn load(root: &Path, folders: &[&str], extension: &str) -> Result<Self> {
        let mut files = Vec::new();
        for folder in folders {
            collect(&root.join(folder), extension, &mut files)?;
        }
        files.sort();
        let mut app = App {
            files: Vec::new(),
            texts: Texts::new(),
            named: Texts::new(),
        };
        for path in files {
            let source = std::fs::read_to_string(&path)?.replace("\r\n", "\n");
            let name = path
                .strip_prefix(root)?
                .to_string_lossy()
                .replace('\\', "/");
            for literal in literals(&source, extension == "swift") {
                let place = format!("{name}:{}", literal.line);
                if literal.named {
                    app.named
                        .entry(literal.text.clone())
                        .or_insert(place.clone());
                }
                app.texts.entry(literal.text).or_insert(place);
            }
            app.files.push((name, source));
        }
        Ok(app)
    }

    fn contains(&self, parts: &[String]) -> bool {
        self.files
            .iter()
            .any(|(_, source)| parts.iter().any(|it| source.contains(it)))
    }
}

fn collect(folder: &Path, extension: &str, files: &mut Vec<PathBuf>) -> Result<()> {
    for entry in std::fs::read_dir(folder)? {
        let path = entry?.path();
        if path.is_dir() {
            if !path.ends_with("bin") && !path.ends_with("obj") {
                collect(&path, extension, files)?;
            }
        } else if path.extension().is_some_and(|it| it == extension) {
            files.push(path);
        }
    }
    Ok(())
}

struct Literal {
    text: String,
    line: usize,
    named: bool,
}

/// All string literals, also those in the values of others. `\(value)` in Swift
/// becomes `{0}`, as in the translations.
fn literals(source: &str, swift: bool) -> Vec<Literal> {
    let chars: Vec<char> = source.chars().collect();
    let mut result = Vec::new();
    let (mut at, mut line) = (0, 1);
    while at < chars.len() {
        match chars[at] {
            '\n' => line += 1,
            '/' if chars.get(at + 1) == Some(&'/') => {
                while at < chars.len() && chars[at] != '\n' {
                    at += 1;
                }
                continue;
            }
            // '"' and '\'' in C#. An apostrophe has no meaning in Swift.
            '\'' if !swift => {
                let end = if chars.get(at + 1) == Some(&'\\') {
                    3
                } else {
                    2
                };
                if chars.get(at + end) == Some(&'\'') {
                    at += end;
                }
            }
            '"' => {
                let before: String = chars[at.saturating_sub(24)..at].iter().collect();
                let start = result.len();
                at = literal(&chars, at, swift, line, &mut result);
                let named: &[&str] = match swift {
                    true => &[
                        "String(localized: ",
                        " Text(",
                        "Button(",
                        "Toggle(",
                        "Label(",
                    ],
                    false => &["T[", "T.Format(", "t[", "t.Format("],
                };
                if let Some(outer) = result.get_mut(start) {
                    outer.named = named.iter().any(|it| before.ends_with(it));
                }
                continue;
            }
            _ => {}
        }
        at += 1;
    }
    result
}

/// Reads the literal at a quote, and those in its values. Returns what follows.
fn literal(
    chars: &[char],
    mut at: usize,
    swift: bool,
    line: usize,
    result: &mut Vec<Literal>,
) -> usize {
    let index = result.len();
    result.push(Literal {
        text: String::new(),
        line,
        named: false,
    });
    let mut text = String::new();
    let mut values = 0;
    // A C# literal with values, such as $"{name}".
    let interpolated = !swift && at > 0 && chars[at - 1] == '$';
    at += 1;
    while at < chars.len() && chars[at] != '"' && chars[at] != '\n' {
        if interpolated && chars[at] == '{' && chars.get(at + 1) != Some(&'{') {
            at = value(chars, at + 1, ['{', '}'], swift, line, result);
            text.push_str(&format!("{{{values}}}"));
            values += 1;
            continue;
        }
        if interpolated && chars[at] == '{' {
            text.push('{');
            at += 2;
            continue;
        }
        if chars[at] != '\\' {
            text.push(chars[at]);
            at += 1;
            continue;
        }
        let next = chars.get(at + 1).copied().unwrap_or('\\');
        at += 2;
        if !swift || next != '(' {
            text.push(if next == 'n' { '\n' } else { next });
            continue;
        }
        at = value(chars, at, ['(', ')'], swift, line, result);
        text.push_str(&format!("{{{values}}}"));
        values += 1;
    }
    result[index].text = text;
    at + 1
}

/// Reads the code of a value up to its closing bracket. Returns what follows.
fn value(
    chars: &[char],
    mut at: usize,
    brackets: [char; 2],
    swift: bool,
    line: usize,
    result: &mut Vec<Literal>,
) -> usize {
    let mut depth = 1;
    while depth > 0 && at < chars.len() {
        if chars[at] == '"' {
            let named = at >= 2 && chars[at - 2..at] == ['T', '['];
            let index = result.len();
            at = literal(chars, at, swift, line, result);
            result[index].named = named;
            continue;
        }
        if chars[at] == brackets[0] {
            depth += 1;
        } else if chars[at] == brackets[1] {
            depth -= 1;
        }
        at += 1;
    }
    at
}

fn pascal(name: &str) -> String {
    name[..1].to_uppercase() + &name[1..]
}

/// The differences that nobody has explained, as advice for a developer.
pub fn differences(root: &Path) -> Result<Vec<String>> {
    let json = |path: &str| -> Result<Value> {
        Ok(serde_json::from_str(&std::fs::read_to_string(
            root.join(path),
        )?)?)
    };
    let known: BTreeSet<String> =
        serde_json::from_value::<BTreeMap<String, String>>(json("translations/en.json")?)?
            .into_keys()
            .collect();
    let intended: Intended = serde_json::from_value(json("bridge/parity.json")?)?;
    let messages = json("bridge/messages.json")?;
    let apps = [
        App::load(
            root,
            &[
                "macos/Sources",
                "macos/ShareExtension",
                "macos/Shared",
                "macos/Widgets",
            ],
            "swift",
        )?,
        App::load(root, &["windows/LocalSend", "windows/LocalSend.Core"], "cs")?,
    ];
    let mut result = compare_texts(&apps, &known, &intended);
    result.extend(compare_protocol(&apps, &messages));
    Ok(result)
}

fn compare_texts(apps: &[App; 2], known: &BTreeSet<String>, intended: &Intended) -> Vec<String> {
    let mut result = Vec::new();
    // Listed differences by platform, to find those that no longer exist.
    let mut listed: [BTreeSet<&str>; 2] = Default::default();
    for [mac, windows] in &intended.same {
        for (index, (own, other)) in [(mac, windows), (windows, mac)].into_iter().enumerate() {
            if apps[index].texts.contains_key(own) {
                listed[index].insert(own);
            } else {
                result.push(format!(
                    "{} no longer uses {own:?}, which parity.json calls the same as {other:?}. Remove that feature from the other app too, or change parity.json.",
                    PLATFORMS[index]
                ));
            }
        }
    }
    for only in &intended.only {
        let Some(index) = PLATFORMS.iter().position(|it| *it == only.platform) else {
            result.push(format!("parity.json: {:?} is no platform.", only.platform));
            continue;
        };
        if only.reason.trim().is_empty() {
            result.push(format!("parity.json: {:?} needs a reason.", only.feature));
        }
        listed[index].extend(only.texts.iter().map(String::as_str));
    }
    for (index, app) in apps.iter().enumerate() {
        let (own, other) = (PLATFORMS[index], PLATFORMS[1 - index]);
        for text in known {
            let one_sided =
                app.texts.contains_key(text) && !apps[1 - index].texts.contains_key(text);
            let listed = listed[index].contains(text.as_str());
            if one_sided && !listed {
                result.push(format!(
                    "Only {own} has {text:?} ({}). Build it for {other} too, or explain in bridge/parity.json why not.",
                    app.texts[text]
                ));
            } else if listed && !one_sided {
                result.push(format!(
                    "parity.json lists {text:?} for {own}, but that is no longer a difference. Remove it there."
                ));
            }
        }
        for text in listed[index].iter().filter(|it| !known.contains(**it)) {
            result.push(format!(
                "parity.json lists {text:?}, which is not in translations/en.json."
            ));
        }
        for (text, place) in &app.named {
            let translatable = text
                .split(['{', '}'])
                .step_by(2)
                .any(|it| it.chars().any(char::is_alphabetic));
            if translatable && !known.contains(text) && text != "LocalSend" {
                result.push(format!(
                    "{own} uses {text:?} ({place}), which is not in translations/en.json. Add it with localsend-tools texts --update."
                ));
            }
        }
    }
    result
}

/// Every command, event and setting has to be used by both apps.
fn compare_protocol(apps: &[App; 2], messages: &Value) -> Vec<String> {
    let mut result = Vec::new();
    let mut check = |what: &str, name: &str, uses: [Vec<String>; 2]| {
        for (index, app) in apps.iter().enumerate() {
            if !app.contains(&uses[index]) {
                result.push(format!(
                    "{} does not use the {what} {name:?} of the bridge.",
                    PLATFORMS[index]
                ));
            }
        }
    };
    let names = |kind: &str, key: &str| -> BTreeSet<String> {
        let list = messages[kind].as_array().into_iter().flatten();
        list.filter_map(|it| Some(it[key].as_str()?.to_string()))
            .collect()
    };
    for name in names("commands", "command") {
        let uses = [
            vec![format!("send(\"{name}\"")],
            vec![format!("command = \"{name}\"")],
        ];
        check("command", &name, uses);
    }
    for name in names("events", "event") {
        let uses = [
            vec![format!("case .{name}"), format!("case let .{name}")],
            vec![format!("case \"{name}\"")],
        ];
        check("event", &name, uses);
    }
    let events = messages["events"].as_array().into_iter().flatten();
    let settings = events
        .filter(|it| it["event"] == "settings")
        .filter_map(|it| it["settings"].as_object());
    for name in settings.flat_map(|it| it.keys()) {
        let uses = [
            // Both read the value, and change it through the same path.
            vec![format!("shared.{name}"), format!("settings.{name}")],
            vec![
                format!("S.{}", pascal(name)),
                format!("Options.{}", pascal(name)),
            ],
        ];
        check("setting", name, uses);
    }
    result
}

#[cfg(test)]
mod tests {
    use super::*;

    fn app(texts: &[&str]) -> App {
        let texts: Texts = texts
            .iter()
            .map(|it| (it.to_string(), "File:1".to_string()))
            .collect();
        App {
            files: Vec::new(),
            named: Texts::new(),
            texts,
        }
    }

    #[test]
    fn both_apps_have_the_same_features() {
        let root = Path::new(env!("CARGO_MANIFEST_DIR")).parent().unwrap();
        let found = differences(root).unwrap();
        assert!(found.is_empty(), "\n{}\n", found.join("\n"));
    }

    #[test]
    fn literals_are_read_from_both_languages() {
        let texts = |source, swift| -> Vec<_> {
            literals(source, swift)
                .into_iter()
                .map(|it| (it.text, it.line, it.named))
                .collect()
        };
        assert_eq!(
            texts(
                "// \"No\"\nString(localized: \"\\(name(\"in\")) of \\(b)\")",
                true
            ),
            [
                ("{0} of {1}".to_string(), 2, true),
                ("in".to_string(), 2, false)
            ]
        );
        assert_eq!(
            texts("var a = '\"'; T[\"A \\\"b\\\"\"]; F(\"c\")", false),
            [
                ("A \"b\"".to_string(), 1, true),
                ("c".to_string(), 1, false)
            ]
        );
        assert_eq!(
            texts("$\"{{{a} {T[\"b\"]}\"", false),
            [
                ("{{0} {1}".to_string(), 1, false),
                ("b".to_string(), 1, true)
            ]
        );
    }

    #[test]
    fn new_and_solved_differences_are_reported() {
        let known = ["Both", "New", "Finder", "Explorer", "Tags"].map(String::from);
        let known = BTreeSet::from(known);
        let intended = |texts: &[&str]| Intended {
            same: vec![["Finder".to_string(), "Explorer".to_string()]],
            only: vec![Only {
                feature: "Tags".to_string(),
                platform: "macOS".to_string(),
                reason: "Windows has none".to_string(),
                texts: texts.iter().map(|it| it.to_string()).collect(),
            }],
        };
        let mac = ["Both", "Finder", "Tags"];
        let windows = ["Both", "Explorer"];
        let compare = |mac: &[&str], windows: &[&str], texts: &[&str]| {
            compare_texts(&[app(mac), app(windows)], &known, &intended(texts))
        };
        assert!(compare(&mac, &windows, &["Tags"]).is_empty());
        let found = compare(&["Both", "Finder", "Tags", "New"], &windows, &["Tags"]);
        assert_eq!(found.len(), 1);
        assert!(found[0].starts_with("Only macOS has \"New\" (File:1)."));
        // The other app got it, or a renamed text disappeared.
        assert_eq!(
            compare(&mac, &["Both", "Explorer", "Tags"], &["Tags"]).len(),
            1
        );
        assert_eq!(compare(&mac, &["Both"], &["Tags"]).len(), 1);
    }

    #[test]
    fn unused_parts_of_the_protocol_are_reported() {
        let messages = serde_json::json!({
            "commands": [{ "command": "cancel" }],
            "events": [{ "event": "settings", "settings": { "speedLimit": 0 } }],
        });
        let mut apps = [app(&[]), app(&[])];
        let mac = "send(\"cancel\") case let .settings(it) shared.speedLimit";
        apps[0].files.push(("A.swift".to_string(), mac.to_string()));
        let windows = "command = \"cancel\" case \"settings\": S.SpeedLimit";
        apps[1]
            .files
            .push(("A.cs".to_string(), windows.to_string()));
        assert!(compare_protocol(&apps, &messages).is_empty());
        apps[1].files.clear();
        assert_eq!(compare_protocol(&apps, &messages).len(), 3);
    }
}
