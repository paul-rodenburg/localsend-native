# LocalSend Native

LocalSend is a free, open-source app to share files and messages with nearby devices over your local network. It needs no internet connection, account or server.

This repository has native desktop apps for LocalSend, a fork of [localsend/localsend](https://github.com/localsend/localsend):

- **macOS:** a SwiftUI app with Liquid Glass.
- **Windows:** a WinUI 3 app, in development.

Both speak the [LocalSend protocol](https://github.com/localsend/protocol), so they work with the LocalSend apps on your other devices.

- [Download](#download)
- [Features](#features)
- [Updates](#updates)
- [Setup](#setup)
- [Troubleshooting](#troubleshooting)
- [How it works](#how-it-works)
- [Building](#building)
- [Command line](#command-line)
- [Contributing](#contributing)

## Download

Get the apps from [GitHub Releases](https://github.com/paul-rodenburg/localsend-native/releases).

| Platform | App     | Requirements                     | File                            |
|----------|---------|----------------------------------|---------------------------------|
| macOS    | SwiftUI | macOS 26 or later, Apple silicon | `LocalSend-<version>-macOS.dmg` |
| Windows  | WinUI 3 | In development, not released yet |                                 |

**macOS:** open the disk image and drag LocalSend to **Applications**. If macOS blocks the first launch, open **System Settings > Privacy & Security** and choose **Open Anyway**. Then allow access to the local network, because LocalSend cannot find other devices without it.

The macOS app is available in English, Dutch, French, German and Spanish. More languages can be [added](#contributing).

## Features

These describe the macOS app.

**Sending and receiving**

- Send files, folders, links and text to one or more devices. Drop them on the window, a device or the menu bar icon, or paste them.
- Send to a favorite that is away. The files follow when it is back.
- Send everything that appears in a folder automatically.
- Save photos, videos and other kinds of files in their own folders, or make a folder for each sender. Received photos can go straight to Photos.
- Convert HEIC photos to JPEG, and limit the speed.
- Exchange files with devices that only have a browser, through a link or QR code.

**Devices and security**

- Choose who can find your Mac: everyone, your favorites or nobody. You can set this for each network.
- Accept files per request, or automatically from your favorites. Each favorite can have its own rule, folder, name and icon.
- Block devices, and protect your Mac with a PIN.
- Show the name of your Mac, a name of your own, or a random name such as "Cute Pumpkin".

**Part of macOS**

- Send from other apps with the Share menu or **Services > Send with LocalSend**. Turn the Share menu on once in **Settings > General**.
- Use LocalSend in Shortcuts, Siri and Spotlight.
- Add your favorites to the desktop as a widget, or to Control Center.
- Accept files in the notification, and find them later by sender with Finder tags.

**Between the native apps**

- Continue a transfer after the connection was lost.
- Pair two computers with a QR code, and share the clipboard between them.

These last two need LocalSend Native on both sides. Everything else works with the original LocalSend app, too. To never use anything but the original protocol, turn on **Settings > Network > Compatibility mode**.

The history, statistics, a connection check, your own keyboard shortcuts and a backup of your settings are also there.

## Updates

The macOS app checks GitHub Releases when it starts and downloads a new version in the background. It is installed when you quit, or right away with **Restart and Update**. Every update is verified with a signature before it is installed.

**Settings > Updates** has the release notes, prereleases, earlier versions and the switch for automatic updates. Without automatic updates, use **LocalSend > Check for Updates…**. These checks are the only time the app itself contacts the internet.

The release notes are also in [versions.md](versions.md).

## Setup

LocalSend normally works right away. If devices cannot find each other, allow this traffic in your firewall:

| Traffic  | Protocol | Port  |
|----------|----------|-------|
| Incoming | TCP, UDP | 53317 |
| Outgoing | TCP, UDP | Any   |

Only one app can use port 53317. If another copy of LocalSend is running, the macOS app offers a different port. Some devices then no longer find your Mac on their own, so quit the other copy if you can.

## Troubleshooting

| Problem              | Platform | Solution                                                                                                                    |
|----------------------|----------|-----------------------------------------------------------------------------------------------------------------------------|
| Device not visible   | Any      | Turn off AP isolation on your router. It blocks connections between devices, and is often on for guest networks.            |
| Device not visible   | Any      | Allow local network traffic in your VPN, or turn the VPN off for a moment.                                                  |
| Device not visible   | macOS    | Turn LocalSend off and on again in **System Settings > Privacy & Security > Local Network**.                                |
| Device not visible   | macOS    | Use **View > Check the Connection…** to see what is wrong.                                                                  |
| Device not visible   | macOS    | Enter the address of the other device with **View > Connect to Address…**, then add the device to your favorites.           |
| Device not visible   | Windows  | Set your network to **Private** in the Windows settings. Windows blocks more on public networks.                            |
| Transfers are slow   | Any      | Use a 5 GHz Wi-Fi network or a cable.                                                                                       |

## How it works

Devices find each other with multicast messages on the local network and exchange files over HTTPS. Each device makes its own certificate, and favorites are recognized by it. Your files go straight to the other device. The exception is a browser link, which uses plain HTTP unless you turn on encryption.

| Path             | Contents                                                           |
|------------------|--------------------------------------------------------------------|
| `macos/`         | The macOS app                                                      |
| `bridge/`        | Everything the native apps share, in Rust                          |
| `translations/`  | The languages of the native apps                                   |
| `packages/core/` | The LocalSend protocol in Rust: discovery, server and client       |
| `cli/`           | The command line client                                            |

## Building

### macOS

Install Xcode 27 and [Rust](https://www.rust-lang.org/tools/install), then run:

```bash
macos/build.sh
open macos/.build/LocalSend.app
```

The [macOS guide](macos/README.md) explains the structure, the tests and how to publish a release.

### Windows

The [WinUI 3 app](windows/) uses the same [Rust bridge](bridge/README.md), translations and release notes as macOS. Install .NET 10 SDK, Rust with the MSVC toolchain and Visual Studio C++ build tools with a Windows SDK. Run these commands from the repository root in PowerShell.

```powershell
dotnet build windows/LocalSend.slnx -p:Platform=x64
dotnet test windows/LocalSend.Tests -p:Platform=x64
dotnet run --project windows/LocalSend -p:Platform=x64
```

The build compiles and copies `localsend_bridge.dll`. For ARM64 use `Platform=ARM64`. That needs clang, for example from `winget install LLVM.LLVM`, the C++ build tools for ARM64 from the Visual Studio Installer, and on an x64 PC also `rustup target add aarch64-pc-windows-msvc`. For a Velopack release run `.\build.ps1`. The script puts the installers, portable ZIPs and update feeds for x64 and ARM64 in `releases\<version>`. Upload all of these files to the GitHub release. Use `-Platform x64` to build only one. The version in `windows/Directory.Build.props` follows the first heading of `versions.md`, padded to three components. The signed Inno workflow additionally registers the Windows share target.

The signed Windows workflows read `WINDOWS_SIGNING_ACCOUNT` and `WINDOWS_SIGNING_PROFILE` from the GitHub `packaging` environment. The share-target manifests use `CN=Paul Rodenburg`. Keep both manifests in sync with the certificate subject.

Windows preferences are in `%APPDATA%\LocalSend\windows.json`. The engine keeps its data in the adjacent `Native` folder. The Velopack ZIP uses its own portable profile. For other portable builds put an empty JSON object in `windows.json` beside the executable or beside Velopack’s `Update.exe`. Older `settings.json` files are left untouched.

Pass files, folders, `--text "message"` or a [native link](bridge/FEATURES.md) to the executable. Use `--hidden` to start in the tray.

## Command line

`localsend-cli` sends and receives files in a terminal. Build it with Rust:

```bash
cargo build --release -p localsend-cli
```

The program is then in `target/release`. Start it without arguments to receive files, or use `send`:

```bash
localsend-cli send report.pdf photo.jpg ./project-backup
localsend-cli send --to "Cute Tomato" report.pdf
localsend-cli send --to 192.168.27.26 report.pdf
localsend-cli send --to "Cute Tomato" --text "https://localsend.org"
echo "Hello" | localsend-cli send --to "Cute Tomato" --text -
```

Without `--to` you pick the device from a list. A name has to match exactly one device, and an address is tried on port 53317. Folders keep their structure, but empty folders are not sent. Run `localsend-cli --help` for all options and hotkeys.

## Contributing

Report bugs and ideas for the native apps in the [issues of this repository](https://github.com/paul-rodenburg/localsend-native/issues). To translate the apps, edit your language in `translations/`. The [bridge guide](bridge/README.md#translations) explains how. Changes to the protocol belong in the [original project](https://github.com/localsend/localsend).

## Credits

Paul Rodenburg publishes the native Windows app. LocalSend is made by [Tien Nam Do and its contributors](https://github.com/localsend/localsend/graphs/contributors). It is available under the [Apache License 2.0](LICENSE), as are the apps in this repository.
