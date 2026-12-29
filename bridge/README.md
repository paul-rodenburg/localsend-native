# LocalSend bridge

The part that the native apps for macOS and Windows share. It has all the logic: settings, devices, transfers, the queue, history, statistics, translations and release notes.
An app draws the interface and does what only its system can do, such as notifications and file dialogs.

A feature that is made here reaches both apps with little work. [FEATURES.md](FEATURES.md) lists what each app has to do for every feature.

## Interface

There are four C functions, declared in [include/localsend.h](include/localsend.h). All data is JSON.

| Function          | What it does                                                                     |
|-------------------|----------------------------------------------------------------------------------|
| `localsend_start` | Starts the bridge. Its callback receives every event, on a background thread.    |
| `localsend_send`  | Sends a command. The answer comes as an event.                                   |
| `localsend_ask`   | Answers a question about translations or release notes right away.               |
| `localsend_free`  | Releases an answer of `localsend_ask`.                                           |

[src/protocol.rs](src/protocol.rs) explains every command and event, and [messages.json](messages.json) has an example of each.
The bridge keeps the state. An app shows the last `devices`, `history`, `settings` and other events, and sends a command to change something.

The [Windows binding](../windows/LocalSend.Core/Native.cs) keeps the callback alive and copies the JSON while the pointer is valid. [BridgeEvents.cs](../windows/LocalSend/BridgeEvents.cs) dispatches it to the UI thread, where [LocalSendApp.cs](../windows/LocalSend.Core/LocalSendApp.cs) updates the snapshots.

## Build

```bash
cargo build --release -p localsend-bridge
```

The result is in `target/release`: `localsend_bridge.dll` for Windows, and a static library for macOS that `macos/build.sh` uses.

## Test

```bash
cargo test -p localsend-bridge
dotnet test windows/LocalSend.Tests -p:Platform=x64
macos/Tests/messages.sh    # checks that the macOS app understands every message
```

After a change to the protocol, update the examples with `UPDATE_MESSAGES=1 cargo test -p localsend-bridge --test messages`. Both clients test against this file.

To try an app with only one computer, start another device next to it. With `original` at the end it behaves like the original LocalSend app:

```bash
cargo run -p localsend-bridge --example peer -- /tmp/peer "Test device" 53400
```

## Working with the original app

Sending and receiving use the normal LocalSend protocol, so the original app sees no difference. Continuing an interrupted transfer, pairing and the shared clipboard use extra addresses below `/api/localsend/native/v1/`, only after the other device has said that it knows them.
The setting `compatibility` turns all of these off.

## Translations

`translations/<language>.json` in the root has the texts of both apps. The key is the English text, and `{0}` stands for a value.

- **Add a text:** use it in the app, then add it to `en.json`. `macos/build.sh` prints the command when a text is missing. The Windows app can pass a JSON list of its texts to the same command: `localsend-tools texts --update texts.json`.
- **Translate:** edit the file of the language. The unit tests check that the values match.
- **Start from the original app:** `localsend-tools reuse` copies texts that the Flutter app has already translated.

`localsend-tools parity` lists the texts and messages that only one of the apps uses. [FEATURES.md](FEATURES.md) explains how to bring a feature to the other app.

An app offers a language once 90% of it is translated, so that nobody gets a half-English app. That is the case for English, Dutch, German, French and Spanish. The others only have the texts of the original app so far, about 10%.

Windows asks for a whole language at once with `{"call": "translations", "language": "nl"}`. The macOS build makes `.strings` files with `localsend-tools lproj`.

## Release notes

[versions.md](../versions.md) has the notes of both apps. Text directly below a version is for both, and text below `### macOS` or `### Windows` is for one:

```markdown
## 1.1

- Both apps can do this.

### Windows

- Only the Windows app can do this.
```

`localsend-tools notes 1.1 Windows` prints the text for a GitHub release, and the question `releaseNotes` gives an app all versions.

## Icons

The bridge names device icons, and the user can choose one of them. These are matching symbols:

| Name      | macOS             | Windows (Segoe Fluent Icons) |
|-----------|-------------------|------------------------------|
| `phone`   | `iphone`          | `E8EA`                       |
| `tablet`  | `ipad`            | `E70A`                       |
| `laptop`  | `macbook`         | `E7F8`                       |
| `desktop` | `desktopcomputer` | `E977`                       |
| `server`  | `server.rack`     | `E968`                       |
| `tv`      | `tv`              | `E7F4`                       |
| `game`    | `gamecontroller`  | `E7FC`                       |
| `camera`  | `camera`          | `E722`                       |
| `printer` | `printer`         | `E749`                       |
| `home`    | `house`           | `E80F`                       |
| `work`    | `briefcase`       | `E821`                       |
| `person`  | `person`          | `E77B`                       |
| `heart`   | `heart`           | `EB51`                       |
