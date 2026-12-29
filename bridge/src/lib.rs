//! Connects the LocalSend core to the native apps for macOS and Windows.
//!
//! [`engine`] owns the server, the discovery and every transfer. An app
//! talks to it with JSON: it queues [`protocol::Command`]s and receives
//! [`protocol::Event`]s through one callback, see `include/localsend.h`.

pub mod engine;
mod extras;
mod files;
mod identity;
mod limiter;
mod network;
mod outgoing;
pub mod protocol;
mod receive;
mod send;
pub mod settings;
pub mod texts;

use protocol::{Command, Event};
use std::ffi::{CStr, CString, c_char};
use std::sync::{Arc, OnceLock};
use tokio::sync::mpsc;

static COMMANDS: OnceLock<mpsc::UnboundedSender<Command>> = OnceLock::new();

/// Starts the engine on its own threads. Returns `false` when it already runs
/// or the runtime cannot be created.
#[unsafe(no_mangle)]
pub extern "C" fn localsend_start(callback: extern "C" fn(*const c_char)) -> bool {
    let (commands_tx, commands_rx) = mpsc::unbounded_channel();
    if COMMANDS.set(commands_tx).is_err() {
        return false;
    }
    let Ok(runtime) = tokio::runtime::Runtime::new() else {
        return false;
    };
    let emit = Arc::new(move |event: Event| {
        // JSON escapes NUL, so the conversion cannot fail on content.
        if let Ok(json) = serde_json::to_string(&event)
            && let Ok(json) = CString::new(json)
        {
            callback(json.as_ptr());
        }
    });
    std::thread::spawn(move || runtime.block_on(engine::run(commands_rx, emit)));
    true
}

/// Queues a JSON command.
///
/// # Safety
/// `command` must be a valid NUL-terminated string.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn localsend_send(command: *const c_char) -> bool {
    if command.is_null() {
        return false;
    }
    // SAFETY: guaranteed by the caller.
    let json = unsafe { CStr::from_ptr(command) };
    match (serde_json::from_slice(json.to_bytes()), COMMANDS.get()) {
        (Ok(command), Some(commands)) => commands.send(command).is_ok(),
        _ => false,
    }
}

#[derive(serde::Deserialize)]
#[serde(
    tag = "call",
    rename_all = "camelCase",
    rename_all_fields = "camelCase"
)]
enum Call {
    /// All texts of a language, by their English text.
    Translations {
        language: String,
        #[serde(default)]
        platform: String,
    },
    /// The languages, with how much of each is translated.
    Languages,
    /// The versions in `versions.md` with the notes for one platform.
    ReleaseNotes { markdown: String, platform: String },
}

/// Answers a question that does not need the engine, also before it starts.
/// The caller has to release the result with [`localsend_free`].
///
/// # Safety
/// `question` must be a valid NUL-terminated string.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn localsend_ask(question: *const c_char) -> *mut c_char {
    if question.is_null() {
        return std::ptr::null_mut();
    }
    // SAFETY: guaranteed by the caller.
    let json = unsafe { CStr::from_ptr(question) };
    let answer = match serde_json::from_slice(json.to_bytes()) {
        Ok(Call::Translations { language, platform }) => {
            serde_json::to_string(&texts::translations(&language, &platform))
        }
        Ok(Call::Languages) => serde_json::to_string(&texts::languages()),
        Ok(Call::ReleaseNotes { markdown, platform }) => {
            serde_json::to_string(&texts::release_notes(&markdown, &platform))
        }
        Err(_) => return std::ptr::null_mut(),
    };
    answer
        .ok()
        .and_then(|it| CString::new(it).ok())
        .map_or(std::ptr::null_mut(), CString::into_raw)
}

/// # Safety
/// `answer` must come from [`localsend_ask`], and is not valid afterwards.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn localsend_free(answer: *mut c_char) {
    if !answer.is_null() {
        // SAFETY: guaranteed by the caller.
        drop(unsafe { CString::from_raw(answer) });
    }
}
