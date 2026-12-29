//! Embeds every file in `translations/`, so that both apps get the languages from the bridge.

use std::fmt::Write;
use std::path::Path;

fn main() {
    let folder = Path::new(env!("CARGO_MANIFEST_DIR")).join("../translations");
    println!("cargo::rerun-if-changed={}", folder.display());
    let mut files: Vec<_> = std::fs::read_dir(&folder)
        .expect("translations/ is missing")
        .map(|entry| entry.unwrap().path())
        .filter(|path| path.extension().is_some_and(|it| it == "json"))
        .collect();
    files.sort();
    let mut code = String::from("pub static FILES: &[(&str, &str)] = &[\n");
    for path in files {
        let language = path.file_stem().unwrap().to_str().unwrap();
        println!("cargo::rerun-if-changed={}", path.display());
        writeln!(
            code,
            "    ({language:?}, include_str!({:?})),",
            path.canonicalize().unwrap()
        )
        .unwrap();
    }
    code.push_str("];\n");
    let out = Path::new(&std::env::var("OUT_DIR").unwrap()).join("translations.rs");
    std::fs::write(out, code).unwrap();
}
