# Features of the native apps

What the bridge does for each feature, and what is left for an app. Use it as a checklist to give the Windows app the same features as the macOS app.
Commands and events are in [src/protocol.rs](src/protocol.rs).

## Sending and receiving

| Feature                        | The bridge                                                              | The app                                                         | macOS |
|--------------------------------|-------------------------------------------------------------------------|-----------------------------------------------------------------|-------|
| Send files, folders and text   | `send`, `transfer`, `state`, `progress`, `fileState`                    | Drop, paste and file dialogs                                    | Yes   |
| Send to several devices        | One `send` per device                                                   | Choosing several devices                                        | Yes   |
| Send when a favorite is back   | Keeps the queue and starts it by itself                                 | Show the state `queued`. macOS also keeps access to the files   | Yes   |
| Continue a broken transfer     | Waits, asks how much arrived and sends the rest                         | Show the state `interrupted`                                    | Yes   |
| Receive files                  | `request`, `answer`, and `pin` for a sender that needs one              | A window and a notification with buttons                        | Yes   |
| Watched folder                 | `watch` in the settings. Sends files when they are complete             | Choosing the folder and the favorite                            | Yes   |
| HEIC to JPEG                   | `convertPhotos` in the settings, then `convert` for every photo         | Convert the file and answer with `converted`                    | Yes   |
| Folder by kind or sender       | `folderRules` and `senderFolders` in the settings                       | Choosing folders                                                | Yes   |
| Photos and videos to a library | Nothing                                                                 | Import the received file. macOS uses Photos                     | Yes   |
| Speed limit                    | `speedLimit` in the settings                                            | A list of speeds                                                | Yes   |
| Shared clipboard               | Sends and receives `clipboard` between paired devices                   | Notice a copied text, leave out passwords, write received text  | Yes   |
| Browser link                   | `shareLink`, `receiveLink`, `stopLink`, `downloadRequest`               | Show the address and a QR code                                  | Yes   |
| Compatibility mode             | `compatibility` in the settings                                         | A switch                                                        | Yes   |

## Devices and security

| Feature                 | The bridge                                                          | The app                                                                  | macOS |
|-------------------------|---------------------------------------------------------------------|--------------------------------------------------------------------------|-------|
| Pairing                 | `showPairing` gives the code, `pair` uses one, then `paired`        | Show the QR code, scan or paste one, and open `localsend-native://pair`  | Yes   |
| Block a device          | `setDevice`. Hides it and declines everything                       | A switch and a list                                                      | Yes   |
| Own name and icon       | `setDevice`. Uses the name everywhere                               | An editor. Icon names are in the [README](README.md#icons)               | Yes   |
| Settings per favorite   | `setDevice` with `accept` and `folder`                              | An editor                                                                | Yes   |
| Visibility              | `visibility` in the settings, and the event for what applies now    | A list in the window and the menu bar or tray                            | Yes   |
| Rules per network       | `networkRules` and `newNetworks` in the settings                    | Tell the network with `network`                                          | Yes   |
| PIN and encryption      | In the settings                                                     | Switches                                                                 | Yes   |

## Using the app

| Feature              | The bridge                                                   | The app                                                     | macOS |
|----------------------|--------------------------------------------------------------|-------------------------------------------------------------|-------|
| History              | Keeps sent and received files, `removeHistory`               | A table with previews and **Send Again**                    | Yes   |
| Statistics           | Counts per day and device, `resetStatistics`                 | A chart. The speed graph comes from `progress`              | Yes   |
| Connection check     | `check` gives results with advice in the user's language     | A list with icons                                           | Yes   |
| Backup               | `backup` and `restore`. Works between Windows and macOS      | File dialogs, and its own settings in `app`                 | Yes   |
| Languages            | `translations/` and the question `translations`              | Show the texts and let the user choose                      | Yes   |
| Release notes        | `versions.md` and the question `releaseNotes`                | A window                                                    | Yes   |
| Keyboard shortcuts   | Nothing                                                      | An editor for the menu commands                             | Yes   |
| Updates              | Nothing                                                      | Install a release from GitHub. macOS uses Sparkle           | Yes   |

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
