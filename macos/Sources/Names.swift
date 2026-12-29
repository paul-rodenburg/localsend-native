import SwiftUI

// The texts and symbols of the values in Engine.swift.

extension AutoAccept {
    var title: String {
        switch self {
        case .off: String(localized: "Off")
        case .favorites: String(localized: "Favorites")
        case .everyone: String(localized: "Everyone")
        }
    }
    var summary: String {
        switch self {
        case .off: String(localized: "You confirm every transfer.")
        case .favorites: String(localized: "Files from your favorites are saved without asking.")
        case .everyone: String(localized: "Anyone on this network can save files to your Mac.")
        }
    }
}

extension Appearance {
    var title: String {
        switch self {
        case .system: String(localized: "System")
        case .light: String(localized: "Light")
        case .dark: String(localized: "Dark")
        }
    }
}

extension NameSource {
    var title: String {
        switch self {
        case .computer: String(localized: "Name of this Mac")
        case .custom: String(localized: "Custom name")
        case .random: String(localized: "Random name")
        }
    }
}

extension Visibility {
    var title: String {
        switch self {
        case .everyone: String(localized: "Everyone")
        case .favorites: String(localized: "Favorites")
        case .hidden: String(localized: "Nobody")
        }
    }
    var summary: String {
        switch self {
        case .everyone: String(localized: "All devices on the network can find this Mac and ask to send files.")
        case .favorites: String(localized: "Only your favorites can find this Mac. Requests from others are declined.")
        case .hidden: String(localized: "No device can find this Mac and all requests are declined. You can still send.")
        }
    }
    var icon: String {
        switch self {
        case .everyone: "eye"
        case .favorites: "star"
        case .hidden: "eye.slash"
        }
    }
}

extension FileKind {
    var title: String {
        switch self {
        case .photos: String(localized: "Photos")
        case .videos: String(localized: "Videos")
        case .audio: String(localized: "Audio")
        case .documents: String(localized: "Documents")
        case .archives: String(localized: "Archives")
        }
    }
    var icon: String {
        switch self {
        case .photos: "photo"
        case .videos: "film"
        case .audio: "music.note"
        case .documents: "doc.text"
        case .archives: "archivebox"
        }
    }
}

/// The icons that the user can give a device. The names are shared with the Windows app, see bridge/README.md.
enum DeviceSymbol: String, CaseIterable, Identifiable {
    case phone, tablet, laptop, desktop, server, tv, game, camera, printer, home, work, person, heart
    var id: Self { self }

    var system: String {
        switch self {
        case .phone: "iphone"
        case .tablet: "ipad"
        case .laptop: "macbook"
        case .desktop: "desktopcomputer"
        case .server: "server.rack"
        case .tv: "tv"
        case .game: "gamecontroller"
        case .camera: "camera"
        case .printer: "printer"
        case .home: "house"
        case .work: "briefcase"
        case .person: "person"
        case .heart: "heart"
        }
    }

    var title: String {
        switch self {
        case .phone: String(localized: "Phone")
        case .tablet: String(localized: "Tablet")
        case .laptop: String(localized: "Laptop")
        case .desktop: String(localized: "Desktop")
        case .server: String(localized: "Server")
        case .tv: String(localized: "TV")
        case .game: String(localized: "Game console")
        case .camera: String(localized: "Camera")
        case .printer: String(localized: "Printer")
        case .home: String(localized: "Home")
        case .work: String(localized: "Work")
        case .person: String(localized: "Person")
        case .heart: String(localized: "Heart")
        }
    }

    static func symbol(icon: String, kind: String, model: String?) -> String {
        if let chosen = DeviceSymbol(rawValue: icon) { return chosen.system }
        return switch kind {
        case "mobile": "iphone"
        case "web": "globe"
        case "headless": "apple.terminal"
        case "server": "server.rack"
        default: model?.localizedCaseInsensitiveContains("mac") == true ? "macbook" : "desktopcomputer"
        }
    }
}

extension Device {
    var symbol: String { DeviceSymbol.symbol(icon: icon, kind: kind, model: model) }

    /// The model and the address, without a model that repeats the name.
    var details: String {
        let offline = online ? nil : String(localized: "Not nearby")
        let known = name == alias ? nil : alias
        return [offline, known, model, online ? address?.host : nil].compactMap { $0 }.filter { !$0.isEmpty && $0 != name }.joined(separator: " · ")
    }
}

extension KnownDevice {
    var symbol: String { DeviceSymbol.symbol(icon: icon, kind: kind, model: model) }
}

extension [Device] {
    /// The names in a sentence.
    var names: String { map(\.name).formatted(.list(type: .and)) }
}

func abbreviated(_ path: String) -> String { (path as NSString).abbreviatingWithTildeInPath }

func bytes(_ count: Int64) -> String { count.formatted(.byteCount(style: .file, spellsOutZero: false)) }

func fileCount(_ count: Int) -> String { count == 1 ? String(localized: "1 file") : String(localized: "\(count) files") }
