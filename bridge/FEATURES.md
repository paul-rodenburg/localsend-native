# Features of the native apps

Both native apps use these commands and events. The [Windows client](../windows/LocalSend.Core/LocalSendApp.cs) keeps UI snapshots and [dispatches system interactions](../windows/LocalSend/BridgeEvents.cs) on the WinUI thread.
Commands and events are in [src/protocol.rs](src/protocol.rs).

## Keeping both apps the same

Both apps have the same pages with the same buttons, options, order and texts, so that a user of one knows the other. The looks follow the system.

1. Run `cargo run -p localsend-bridge --bin localsend-tools -- parity`. It compares the texts, commands and events that the sources of both apps use, and lists what only one of them has, with the file and line.
2. Build what is missing in the other app. Read the source that the list points to, and use the same English texts.
3. Something that only makes sense on one system goes into [parity.json](parity.json): `same` for two texts with the same meaning, `only` for a feature of one app, with the reason.
4. Add the feature to the tables below.

`cargo test -p localsend-bridge` does the same check, so CI fails until a new feature is in both apps or explained. It only sees differences in texts and messages, not in behavior or layout.

| Part                  | macOS                                              | Windows                                                                 |
|-----------------------|----------------------------------------------------|-------------------------------------------------------------------------|
| Sidebar and transfers | `MainView.swift`, `TransferView.swift`             | `Sidebar.cs`, `MainWindow.cs`, `Pages/TransferPage.cs`                  |
| Pages                 | `SendView.swift`, `ReceiveView.swift` and so on    | `Pages/SendTab.cs`, `Pages/ReceiveTab.cs` and so on                     |
| Dialogs               | `Dialogs.swift`                                    | `Dialogs.cs`                                                            |
| Settings              | `SettingsView.swift` and the views it lists        | `Pages/SettingsHome.cs`, `Pages/Preferences.cs`                         |
| State                 | `AppModel.swift`                                   | `LocalSend.Core/LocalSendApp.cs`, `BridgeEvents.cs`                     |

## Sending and receiving

| Feature                        | The bridge                                                              | The app                                                         | macOS | Windows |
|--------------------------------|-------------------------------------------------------------------------|-----------------------------------------------------------------|-------|---------|
| Send files, folders and text   | `send`, `transfer`, `state`, `progress`, `fileState`                    | Drop, paste and file dialogs                                    | Yes   | Yes     |
| Send to several devices        | One `send` per device                                                   | Choosing several devices                                        | Yes   | Yes     |
| Send when a favorite is back   | Keeps the queue and starts it by itself                                 | Show the state `queued`. macOS also keeps access to the files   | Yes   | Yes     |
| Continue a broken transfer     | Waits, asks how much arrived and sends the rest                         | Show the state `interrupted`                                    | Yes   | Yes     |
| Receive files                  | `request`, `answer`, and `pin` for a sender that needs one              | A window and a notification with buttons                        | Yes   | Yes     |
| Watched folder                 | `watch` in the settings. Sends files when they are complete             | Choosing the folder and the favorite                            | Yes   | Yes     |
| HEIC to JPEG                   | `convertPhotos` in the settings, then `convert` for every photo         | Convert the file and answer with `converted`                    | Yes   | Yes     |
| Folder by kind or sender       | `folderRules` and `senderFolders` in the settings                       | Choosing folders                                                | Yes   | Yes     |
| Photos and videos to a library | Nothing                                                                 | Import the received file. macOS uses Photos                     | Yes   | Yes     |
| Speed limit                    | `speedLimit` in the settings                                            | A list of speeds                                                | Yes   | Yes     |
| Shared clipboard               | Sends and receives `clipboard` between paired devices                   | Notice a copied text, leave out passwords, write received text  | Yes   | Yes     |
| Browser link                   | `shareLink`, `receiveLink`, `stopLink`, `downloadRequest`               | Show the address and a QR code                                  | Yes   | Yes     |
| Compatibility mode             | `compatibility` in the settings                                         | A switch                                                        | Yes   | Yes     |

## Devices and security

| Feature                 | The bridge                                                          | The app                                                                  | macOS | Windows |
|-------------------------|---------------------------------------------------------------------|--------------------------------------------------------------------------|-------|---------|
| Pairing                 | `showPairing` gives the code, `pair` uses one, then `paired`        | Show the QR code, scan or paste one, and open `localsend-native://pair`  | Yes   | Yes     |
| Block a device          | `setDevice`. Hides it and declines everything                       | A switch and a list                                                      | Yes   | Yes     |
| Own name and icon       | `setDevice`. Uses the name everywhere                               | An editor. Icon names are in the [README](README.md#icons)               | Yes   | Yes     |
| Settings per favorite   | `setDevice` with `accept` and `folder`                              | An editor                                                                | Yes   | Yes     |
| Visibility              | `visibility` in the settings, and the event for what applies now    | A list in the window and the menu bar or tray                            | Yes   | Yes     |
| Rules per network       | `networkRules` and `newNetworks` in the settings                    | Tell the network with `network`                                          | Yes   | Yes     |
| PIN and encryption      | In the settings                                                     | Switches                                                                 | Yes   | Yes     |

## Using the app

| Feature              | The bridge                                                   | The app                                                     | macOS | Windows |
|----------------------|--------------------------------------------------------------|-------------------------------------------------------------|-------|---------|
| History              | Keeps sent and received files, `removeHistory`               | A table with previews and **Send Again**                    | Yes   | Yes     |
| Statistics           | Counts per day and device, `resetStatistics`                 | A chart. The speed graph comes from `progress`              | Yes   | Yes     |
| Connection check     | `check` gives results with advice in the user's language     | A list with icons                                           | Yes   | Yes     |
| Backup               | `backup` and `restore`. Works between Windows and macOS      | File dialogs, and its own settings in `app`                 | Yes   | Yes     |
| Languages            | `translations/` and the question `translations`              | Show the texts and let the user choose                      | Yes   | Yes     |
| Release notes        | `versions.md` and the question `releaseNotes`                | A window                                                    | Yes   | Yes     |
| Keyboard shortcuts   | Nothing                                                      | An editor for the menu commands                             | Yes   | Yes     |
| Updates              | Nothing                                                      | Install a release from GitHub. macOS uses Sparkle, Windows Velopack | Yes   | Yes     |

## Fitting in with the system

| Feature                      | macOS                                            | A match on Windows                             |
|------------------------------|--------------------------------------------------|------------------------------------------------|
| Send from other apps         | Share extension and Services                     | Share target                                   |
| Automation                   | Shortcuts, Siri and Spotlight                    | Links and command line arguments               |
| Favorites within reach       | Desktop widgets and a Control Center button      | Widgets board, jump list                       |
| Always at hand               | Menu bar icon that accepts files                 | Tray icon                                      |
| Accept in the notification   | Notification actions                             | Toast buttons                                  |
| Previews of received files   | Quick Look                                       | Thumbnails                                     |
| Find files by sender         | Finder tags                                      | Nothing similar                                |
| Start hidden                 | Login item without a window                      | Startup task without a window                  |

Links that an app has to handle:

| Link                                       | What it does                                                |
|--------------------------------------------|-------------------------------------------------------------|
| `localsend-native://pair?…`                | Opens the pairing dialog. The user still has to confirm     |
| `localsend-native://send?to=<fingerprint>` | Chooses files for a device                                  |
| `localsend-native://add?text=…`            | Adds a text to what is sent                                 |

## Windows integration

- The Windows tray menu has visibility controls and shortcuts to favorites. On systems with jump list support, Windows can also show favorites on the taskbar.
- The signed Inno installer adds the MSIX share target. Explorer’s **Send to** shortcut, drag and drop, paste and command-line arguments work without the share target.
- **Scan with the Camera** needs camera access. JPEG conversion uses the installed Windows codecs and falls back to the original photo if decoding fails.
- Media import copies received photos and videos to a LocalSend subfolder in Pictures or Videos. History still points to the original download.
- Clipboard sharing is opt-in. The app skips text marked as private or excluded from clipboard monitoring. Unmarked text can include passwords.
- The Velopack build supports updates. x64 and ARM64 have their own feed (`win` and `win-arm64`), so an app never gets the other package. The app uses the Windows section of the shared release notes.
