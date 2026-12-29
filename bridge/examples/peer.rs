//! Another device on this computer, to try an app without a second computer.
//! It accepts everything, prints all events and reads JSON commands from the
//! standard input:
//!
//! `cargo run -p localsend-bridge --example peer -- FOLDER NAME PORT [original]`
//!
//! With `original` it behaves like the original LocalSend app.

use localsend_bridge::engine;
use localsend_bridge::protocol::{Command, Event, Platform};
use localsend_bridge::settings::{self, Accept, NameSource, Settings};
use std::path::PathBuf;
use std::sync::Arc;
use tokio::sync::mpsc;

#[tokio::main]
async fn main() {
    let arguments: Vec<_> = std::env::args().skip(1).collect();
    let [folder, name, port, mode @ ..] = arguments.as_slice() else {
        return eprintln!("Usage: peer FOLDER NAME PORT [original]");
    };
    let folder = PathBuf::from(folder);
    let settings = Settings {
        name_source: NameSource::Custom,
        custom_name: name.clone(),
        port: port.parse().expect("PORT is a number"),
        accept: Accept::Everyone,
        compatibility: mode.first().is_some_and(|it| it == "original"),
        ..Settings::default()
    };
    let received = folder.join("received");
    std::fs::create_dir_all(&received).unwrap();
    settings::save(&folder.join("data"), "settings.json", &settings).unwrap();

    let (commands, receiver) = mpsc::unbounded_channel();
    let platform = Platform {
        name: "Windows".to_string(),
        computer_name: name.clone(),
        data_folder: folder.join("data"),
        downloads: received,
        language: "en".to_string(),
        utc_offset: 0,
    };
    commands.send(Command::Start { platform }).unwrap();
    std::thread::spawn(move || {
        for line in std::io::stdin().lines().map_while(Result::ok) {
            match serde_json::from_str(&line) {
                Ok(command) => drop(commands.send(command)),
                Err(error) => eprintln!("{error}"),
            }
        }
        // Without a standard input, such as in the background, it keeps running.
        std::thread::park();
    });
    let print = |event: Event| {
        if !matches!(event, Event::Progress { .. } | Event::Searching { .. }) {
            println!("{}", serde_json::to_string(&event).unwrap());
        }
    };
    engine::run(receiver, Arc::new(print)).await;
}
