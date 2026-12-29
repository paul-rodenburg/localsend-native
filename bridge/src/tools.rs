//! Used by the build scripts of the apps, see `bridge/README.md`.

use localsend_bridge::texts::{self, COMPLETE_PERCENT};
use serde_json::Value;
use std::collections::{BTreeMap, BTreeSet};
use std::path::{Path, PathBuf};
use std::process::ExitCode;

mod parity;

type Table = BTreeMap<String, String>;
type Result<T> = std::result::Result<T, Box<dyn std::error::Error>>;

const USAGE: &str = "Usage:
  localsend-tools version [VERSIONS_FILE]
      Prints the newest version.
  localsend-tools notes VERSION PLATFORM [VERSIONS_FILE]
      Prints the release notes of one version for macOS or Windows.
  localsend-tools texts [--update] FILE...
      Checks that translations/en.json has all texts of the bridge and of the
      files: .stringsdata of swiftc, an Info.plist, or JSON arrays of texts. With --update it
      adds missing ones, and removes texts from the other languages that are gone.
  localsend-tools lproj FOLDER FILE...
      Writes the languages for macOS, for the texts in the .stringsdata files.
  localsend-tools reuse
      Fills gaps with translations of the Flutter app that have the same English text.
  localsend-tools parity
      Lists what only one of the native apps has, except for bridge/parity.json.";

fn root() -> PathBuf {
    Path::new(env!("CARGO_MANIFEST_DIR"))
        .parent()
        .unwrap()
        .to_path_buf()
}

fn read(path: impl AsRef<Path>) -> Result<String> {
    let path = path.as_ref();
    std::fs::read_to_string(path).map_err(|error| format!("{}: {error}", path.display()).into())
}

fn table(path: &Path) -> Result<Table> {
    Ok(serde_json::from_str(&read(path)?)?)
}

fn languages() -> Result<Vec<PathBuf>> {
    let files = std::fs::read_dir(root().join("translations"))?;
    let mut files: Vec<_> = files
        .map(|it| it.map(|it| it.path()))
        .collect::<std::io::Result<_>>()?;
    files.retain(|it| it.extension().is_some_and(|it| it == "json"));
    files.sort();
    Ok(files)
}

fn write(path: &Path, table: &Table) -> Result<()> {
    Ok(std::fs::write(
        path,
        serde_json::to_string_pretty(table)? + "\n",
    )?)
}

/// `%@ of %lld` becomes `{0} of {1}`, together with the types of the values.
fn numbered(format: &str) -> (String, Vec<String>) {
    let mut text = String::new();
    let mut values = Vec::new();
    let mut rest = format;
    while let Some(start) = rest.find('%') {
        text.push_str(&rest[..start]);
        rest = &rest[start + 1..];
        if let Some(after) = rest.strip_prefix('%') {
            text.push('%');
            rest = after;
            continue;
        }
        // An explicit position, as in `%2$@`.
        let digits = rest.bytes().take_while(u8::is_ascii_digit).count();
        let mut index = values.len();
        if digits > 0 && rest[digits..].starts_with('$') {
            index = rest[..digits].parse::<usize>().unwrap() - 1;
            rest = &rest[digits + 1..];
        }
        let kind = ["@", "lld", "llu", "lf", "ld", "d", "f"]
            .into_iter()
            .find(|it| rest.starts_with(it));
        let Some(kind) = kind else {
            text.push('%');
            continue;
        };
        rest = &rest[kind.len()..];
        text.push_str(&format!("{{{index}}}"));
        if values.len() <= index {
            values.resize(index + 1, String::new());
        }
        values[index] = kind.to_string();
    }
    (text + rest, values)
}

/// The way back, with positions, because translations change the order.
fn positioned(text: &str, values: &[String]) -> String {
    let mut text = text.replace('%', if values.is_empty() { "%" } else { "%%" });
    for (index, kind) in values.iter().enumerate() {
        text = text.replace(&format!("{{{index}}}"), &format!("%{}${kind}", index + 1));
    }
    text
}

/// The keys that swiftc found, as they are in the code.
fn swift_keys(path: &Path) -> Result<Vec<String>> {
    let data: Value = serde_json::from_str(&read(path)?)?;
    let tables = data["tables"].as_object().into_iter().flatten();
    let entries = tables.flat_map(|(_, entries)| entries.as_array().into_iter().flatten());
    Ok(entries
        .filter_map(|it| Some(it["key"].as_str()?.to_string()))
        .filter(|it| !it.is_empty())
        .collect())
}

/// The texts of an Info.plist that the system shows: why access is needed, and
/// the name in the Services menu. Returns the file for them, the key and the text.
fn plist_texts(path: &Path) -> Result<Vec<(&'static str, String, String)>> {
    let content = read(path)?;
    let mut texts = Vec::new();
    for part in content.split("<key>").skip(1) {
        let Some((key, rest)) = part.split_once("</key>") else {
            continue;
        };
        let value = rest
            .split_once("<string>")
            .and_then(|it| it.1.split_once("</string>"));
        let Some((value, _)) = value.filter(|_| rest.trim_start().starts_with("<string>")) else {
            continue;
        };
        if key.ends_with("UsageDescription") {
            texts.push(("InfoPlist", key.to_string(), value.to_string()));
        } else if key == "default" {
            texts.push(("ServicesMenu", value.to_string(), value.to_string()));
        }
    }
    Ok(texts)
}

/// Texts without letters are not translated.
fn translatable(text: &str) -> bool {
    let mut words = text.to_string();
    for value in 0..5 {
        words = words.replace(&format!("{{{value}}}"), "");
    }
    words.chars().any(char::is_alphabetic)
}

/// The first text of every `tr(` and `problem(` in the bridge.
fn bridge_texts() -> Result<BTreeSet<String>> {
    let mut texts = BTreeSet::new();
    for name in ["engine", "receive", "send", "outgoing", "extras"] {
        let source = read(root().join(format!("bridge/src/{name}.rs")))?;
        let source = source.split("#[cfg(test)]").next().unwrap();
        // Texts are the only literals that start with a capital or a value and contain a space.
        for literal in source
            .lines()
            .filter(|it| !it.trim_start().starts_with("//"))
            .flat_map(literals)
        {
            let start = literal
                .chars()
                .next()
                .is_some_and(|it| it.is_uppercase() || it == '{');
            if start && literal.contains(' ') && translatable(&literal) {
                texts.insert(literal);
            }
        }
    }
    Ok(texts)
}

fn literals(line: &str) -> Vec<String> {
    let parts: Vec<_> = line.split('"').collect();
    parts
        .iter()
        .skip(1)
        .step_by(2)
        .map(|it| it.to_string())
        .collect()
}

fn check_texts(update: bool, files: &[String]) -> Result<()> {
    let mut texts = bridge_texts()?;
    for file in files {
        let path = Path::new(file);
        match path.extension().and_then(|it| it.to_str()) {
            Some("json") => texts.extend(serde_json::from_str::<Vec<String>>(&read(path)?)?),
            Some("plist") => texts.extend(plist_texts(path)?.into_iter().map(|it| it.2)),
            _ => texts.extend(swift_keys(path)?.iter().map(|it| numbered(it).0)),
        }
    }
    texts.retain(|it| translatable(it));
    let english = root().join("translations/en.json");
    let mut table = table(&english)?;
    let missing: Vec<_> = texts
        .iter()
        .filter(|it| !table.contains_key(*it))
        .cloned()
        .collect();
    if !update {
        if missing.is_empty() {
            return Ok(());
        }
        return Err(format!(
            "translations/en.json misses:\n{}\nAdd them with --update.",
            missing.join("\n")
        )
        .into());
    }
    table.extend(missing.iter().map(|it| (it.clone(), it.clone())));
    write(&english, &table)?;
    for path in languages()? {
        let mut other = self::table(&path)?;
        other.retain(|key, _| table.contains_key(key));
        write(&path, &other)?;
    }
    println!("Added {} texts.", missing.len());
    let unused = table.keys().filter(|it| !texts.contains(*it));
    unused.for_each(|it| println!("Not in these files: {it}"));
    Ok(())
}

/// macOS names Chinese by script and others by region.
fn apple(language: &str) -> &str {
    match language {
        "es-ES" => "es",
        "zh-CN" => "zh-Hans",
        "zh-TW" => "zh-Hant",
        "zh-HK" => "zh-Hant-HK",
        other => other,
    }
}

fn lproj(folder: &str, files: &[String]) -> Result<()> {
    let mut keys = BTreeSet::new();
    let mut plists = Vec::new();
    for file in files.iter().map(Path::new) {
        match file.extension().is_some_and(|it| it == "plist") {
            true => plists.extend(plist_texts(file)?),
            false => keys.extend(swift_keys(file)?),
        }
    }
    let escape = |text: &str| {
        text.replace('\\', "\\\\")
            .replace('"', "\\\"")
            .replace('\n', "\\n")
    };
    let mut all = Vec::new();
    for path in languages()? {
        all.push((
            path.file_stem().unwrap().to_string_lossy().into_owned(),
            table(&path)?,
        ));
    }
    let total = all
        .iter()
        .find(|it| it.0 == "en")
        .map_or(0, |it| it.1.len());
    for (language, table) in all {
        if table.len() * 100 < total * COMPLETE_PERCENT {
            continue;
        }
        let mut content = String::new();
        for key in &keys {
            let (text, values) = numbered(key);
            if let Some(translation) = table.get(&text) {
                let translation = positioned(translation, &values);
                content.push_str(&format!(
                    "\"{}\" = \"{}\";\n",
                    escape(key),
                    escape(&translation)
                ));
            }
        }
        let folder = Path::new(folder).join(format!("{}.lproj", apple(&language)));
        std::fs::create_dir_all(&folder)?;
        std::fs::write(folder.join("Localizable.strings"), content)?;
        for name in ["InfoPlist", "ServicesMenu"] {
            let own = plists.iter().filter(|it| it.0 == name);
            let lines = own.filter_map(|(_, key, text)| {
                Some(format!(
                    "\"{}\" = \"{}\";\n",
                    escape(key),
                    escape(table.get(text)?)
                ))
            });
            let content: String = lines.collect();
            if !content.is_empty() {
                std::fs::write(folder.join(format!("{name}.strings")), content)?;
            }
        }
    }
    Ok(())
}

/// All plain texts of a language of the Flutter app, by their path.
fn flutter(language: &str) -> Result<BTreeMap<String, String>> {
    fn collect(value: &Value, path: String, result: &mut BTreeMap<String, String>) {
        match value {
            Value::String(text) => {
                result.insert(path, text.clone());
            }
            Value::Object(values) => {
                for (key, value) in values.iter().filter(|(key, _)| !key.starts_with('@')) {
                    let name = key.split('(').next().unwrap();
                    let path = if path.is_empty() {
                        name.to_string()
                    } else {
                        format!("{path}.{name}")
                    };
                    collect(value, path, result);
                }
            }
            _ => {}
        }
    }
    let path = root().join(format!("app/assets/i18n/{language}.json"));
    let mut texts = BTreeMap::new();
    collect(
        &serde_json::from_str(&read(path)?)?,
        String::new(),
        &mut texts,
    );
    // Links to other texts, such as `@:general.accept`.
    let copy = texts.clone();
    for text in texts.values_mut() {
        if let Some(target) = text.strip_prefix("@:").and_then(|it| copy.get(it)) {
            *text = target.clone();
        }
    }
    texts.retain(|_, text| !text.contains(['$', '{', '@', '\n']));
    Ok(texts)
}

fn reuse() -> Result<()> {
    let english = table(&root().join("translations/en.json"))?;
    let source = flutter("en")?;
    let plain = |text: &str| text.trim_end_matches(['…', '.', ':', ' ']).to_lowercase();
    // One English text can have several meanings. Those are left out below.
    let mut paths: BTreeMap<String, Vec<&String>> = BTreeMap::new();
    for (path, text) in &source {
        paths.entry(plain(text)).or_default().push(path);
    }
    for file in std::fs::read_dir(root().join("app/assets/i18n"))? {
        let name = file?.file_name().to_string_lossy().into_owned();
        let Some(language) = name
            .strip_suffix(".json")
            .filter(|it| !it.starts_with('_') && *it != "en")
        else {
            continue;
        };
        let texts = flutter(language)?;
        let path = root().join(format!("translations/{language}.json"));
        let mut own = table(&path).unwrap_or_default();
        for key in english.keys().filter(|it| !it.contains('{')) {
            let Some(paths) = paths.get(&plain(key)).filter(|_| !own.contains_key(key)) else {
                continue;
            };
            let found: BTreeSet<_> = paths
                .iter()
                .filter_map(|it| texts.get(*it))
                .map(|it| plain(it))
                .collect();
            let translation = paths.iter().find_map(|it| texts.get(*it));
            if let (1, Some(translation)) = (found.len(), translation) {
                let end = ["…", "."]
                    .into_iter()
                    .find(|it| key.ends_with(it))
                    .unwrap_or("");
                let translation = translation.trim_end_matches(['…', '.', ':', ' ']);
                own.insert(key.clone(), format!("{translation}{end}"));
            }
        }
        if !own.is_empty() {
            write(&path, &own)?;
        }
    }
    Ok(())
}

fn run(arguments: &[String]) -> Result<()> {
    let arguments: Vec<_> = arguments.iter().map(String::as_str).collect();
    let versions =
        |path: Option<&&str>| read(path.map_or(root().join("versions.md"), PathBuf::from));
    let owned = |files: &[&str]| files.iter().map(|it| it.to_string()).collect::<Vec<_>>();
    match arguments.as_slice() {
        ["version", rest @ ..] => {
            let markdown = versions(rest.first())?;
            let version = markdown
                .lines()
                .find_map(texts::version)
                .ok_or("There is no version.")?;
            println!("{version}");
        }
        ["notes", version, platform, rest @ ..] => {
            let notes = texts::release_notes(&versions(rest.first())?, platform);
            let notes = notes.into_iter().find(|it| it.version == *version);
            let notes = notes.ok_or(format!(
                "versions.md has no {platform} notes for {version}."
            ))?;
            println!("{}", notes.markdown);
        }
        ["texts", "--update", files @ ..] => check_texts(true, &owned(files))?,
        ["texts", files @ ..] => check_texts(false, &owned(files))?,
        ["lproj", folder, files @ ..] => lproj(folder, &owned(files))?,
        ["reuse"] => reuse()?,
        ["parity"] => {
            let found = parity::differences(&root())?;
            if !found.is_empty() {
                return Err(found.join("\n").into());
            }
            println!("Both apps have the same features.");
        }
        _ => return Err(USAGE.into()),
    }
    Ok(())
}

fn main() -> ExitCode {
    let arguments: Vec<_> = std::env::args().skip(1).collect();
    match run(&arguments) {
        Ok(()) => ExitCode::SUCCESS,
        Err(error) => {
            eprintln!("{error}");
            ExitCode::FAILURE
        }
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn formats_survive_a_round_trip() {
        let (text, values) = numbered("%@ of %lld (100%%)");
        assert_eq!(text, "{0} of {1} (100%)");
        assert_eq!(
            positioned("{1} van {0} (100%)", &values),
            "%2$lld van %1$@ (100%%)"
        );
        assert_eq!(numbered("%2$@ %1$@").0, "{1} {0}");
        assert_eq!(positioned("100%", &[]), "100%");
    }
}
