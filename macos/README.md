# LocalSend for macOS

A native SwiftUI app for macOS 26 and later, with the design of macOS 27. It speaks the same protocol as the other LocalSend apps, because it uses the same Rust core (`packages/core`).
It replaces the Flutter app on macOS. `app/` has no macOS project anymore.

## Build

Needs Xcode 27 and Rust. There is no Xcode project.

```bash
macos/build.sh
open macos/.build/LocalSend.app
```

`--universal` builds for Apple silicon and Intel, and needs both Rust targets (`rustup target add x86_64-apple-darwin aarch64-apple-darwin`).
The app is signed ad hoc, unless `MACOS_SIGN_IDENTITY` names a certificate. The first heading in `versions.md` is the version.
The first build downloads [Sparkle](https://sparkle-project.org), which installs the updates. A development build cannot update itself.

## Structure

| Path              | What it is                                                                           |
|-------------------|--------------------------------------------------------------------------------------|
| `Sources/`        | The app. `AppModel.swift` holds the state, `Engine.swift` talks to the bridge.       |
| `ShareExtension/` | Hands files from the Share menu to the app.                                          |
| `Widgets/`        | The desktop widget and the Control Center button.                                    |
| `Shared/`         | The list of favorites that the app leaves for the widgets.                           |
| `Resources/`      | App icon (Icon Composer), accent color and menu bar symbol.                          |
| `../bridge/`      | The logic that the Windows app can use, too. See its [guide](../bridge/README.md).   |

Swift sends commands and receives events, both as JSON. They are defined in `bridge/src/protocol.rs`, and `Engine.swift` mirrors them: change both together.

```bash
cargo test -p localsend-bridge    # starts real servers on this computer
macos/Tests/messages.sh           # checks that Swift understands every message, after a build
macos/Tests/updates.sh            # updates a temporary copy from a local server, takes about a minute
```

## Texts and languages

Write the English text in the code. The build stops when it is missing in `translations/en.json` and prints the command that adds it.
The [bridge guide](../bridge/README.md#translations) explains how to translate.

## Publish a release

1. Add a section at the top of `versions.md`, such as `## 1.1` or `## 1.1.1`. The text directly below it is for both apps, and the text below `### macOS` only for this one.
2. Run `macos/build.sh --release`. The files are saved in `macos/.build/releases/<version>/`.
3. Create a GitHub release with the version as its tag, such as `1.1.0`. Another tag has to be passed to the build with `--tag`. Paste the release notes.
4. Attach `LocalSend-<version>-macOS.dmg` and `appcast.xml`. Do not change or rename them, because the feed is signed.

`dmg.sh` makes the disk image and `DiskImage.swift` draws its background. Finder saves the layout, so macOS can ask once whether your terminal may control Finder.

The app looks for the newest release that has both files, so a release with only Windows files does not get in the way.

Updates are signed with the Sparkle key in your Keychain. `build.sh` has the matching public key, and stops when the Keychain has another one. The key can be shared with your other apps. Keep a backup with `macos/.build/sparkle/bin/generate_keys -x <file>`, outside this repository: installed apps refuse updates that are signed with another key.

With a Developer ID, set `MACOS_SIGN_IDENTITY` and `MACOS_NOTARY_PROFILE` to sign and notarize the release. Without one, people have to approve the first launch in System Settings.

## Differences from the Flutter app

- Five languages instead of about 60
- Extra features between native apps, which the compatibility mode turns off: continuing transfers, pairing and the shared clipboard
- Installs its own updates. Earlier versions open on GitHub, because the sandbox and Sparkle do not allow the app to go back by itself
- Its own bundle ID (`org.localsend.native`), so settings, favorites and history are not taken over

Both apps use port 53317 by default. While one of them runs, the other offers a different port.
