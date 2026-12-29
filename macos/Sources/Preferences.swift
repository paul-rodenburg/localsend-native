import AppKit
import Observation
import SystemConfiguration

nonisolated enum Appearance: String, Codable, CaseIterable, Identifiable {
    case system, light, dark
    var id: Self { self }
}

/// The settings that only make sense on a Mac. All others are in `SharedSettings`.
nonisolated struct AppSettings: Codable, Equatable, Sendable {
    var menuBar = true
    var keepRunning = true
    var startHidden = true
    var notifications = true
    var appearance = Appearance.system
    /// Adds the name of the sender as a Finder tag.
    var finderTags = false
    var importPhotos = false
    /// Only the shortcuts that differ from the defaults.
    var shortcuts: [String: String] = [:]

    init() {}

    /// A backup or an older version can miss some of them.
    init(from decoder: Decoder) throws {
        self.init()
        let values = try decoder.container(keyedBy: CodingKeys.self)
        func read<T: Decodable>(_ target: inout T, _ key: CodingKeys) { if let value = try? values.decode(T.self, forKey: key) { target = value } }
        read(&menuBar, .menuBar)
        read(&keepRunning, .keepRunning)
        read(&startHidden, .startHidden)
        read(&notifications, .notifications)
        read(&appearance, .appearance)
        read(&finderTags, .finderTags)
        read(&importPhotos, .importPhotos)
        read(&shortcuts, .shortcuts)
        if !Shortcuts.valid(shortcuts) { shortcuts = [:] }
    }
}

@Observable
final class Preferences {
    @ObservationIgnored private let defaults = UserDefaults.standard
    @ObservationIgnored private var sending: Task<Void, Never>?
    @ObservationIgnored private var sent = SharedSettings()

    /// Mirrors the settings of the engine.
    var shared = SharedSettings() { didSet { if shared != oldValue { sendSoon() } } }
    var app: AppSettings {
        didSet {
            guard app != oldValue else { return }
            defaults.set(try? JSONEncoder().encode(app), forKey: "settings")
            if app.appearance != oldValue.appearance { applyAppearance() }
        }
    }
    private(set) var known: [KnownDevice] = []
    private(set) var computerName = Preferences.currentComputerName

    init() { app = defaults.data(forKey: "settings").flatMap { try? JSONDecoder().decode(AppSettings.self, from: $0) } ?? AppSettings() }

    // MARK: Engine

    /// Settings from the engine: at the start, from a backup or a new random name.
    func receive(_ settings: SharedSettings) {
        sending?.cancel()
        sent = settings
        shared = settings
    }

    func receive(_ devices: [KnownDevice]) {
        known = devices.sorted { $0.name.localizedStandardCompare($1.name) == .orderedAscending }
        forgetFolders()
    }

    /// Waits for a pause in typing, because a new name restarts the network.
    private func sendSoon() {
        sending?.cancel()
        guard shared != sent else { return }
        sending = Task {
            try? await Task.sleep(for: .seconds(0.5))
            if !Task.isCancelled { flush() }
        }
    }

    func flush() {
        sending?.cancel()
        guard shared != sent else { return }
        sent = shared
        Engine.settings(shared)
        forgetFolders()
    }

    private func forgetFolders() { FileAccess.forgetFolders(except: Set(shared.folders + known.compactMap(\.folder))) }

    // MARK: Name

    private static var currentComputerName: String { (SCDynamicStoreCopyComputerName(nil, nil) as String?) ?? "Mac" }

    /// The name that other devices see. Without a custom name it is the name of the Mac.
    var displayName: String {
        let name = switch shared.nameSource {
        case .computer: computerName
        case .custom: shared.customName.trimmingCharacters(in: .whitespacesAndNewlines)
        case .random: shared.randomName
        }
        return name.isEmpty ? computerName : name
    }

    /// The name of the Mac can change in System Settings while the app runs.
    func refreshComputerName() -> Bool {
        let name = Self.currentComputerName
        guard name != computerName else { return false }
        computerName = name
        return true
    }

    func randomizeName() {
        flush()
        Engine.randomName()
    }

    // MARK: Folders

    /// The sandbox links its Downloads folder to the real one.
    static var downloads: URL { URL.downloadsDirectory.resolvingSymlinksInPath() }
    var destination: URL { shared.destination.map { URL(filePath: $0, directoryHint: .isDirectory) } ?? Self.downloads }

    func setDestination(_ url: URL?) {
        if let url { FileAccess.keep(folder: url) }
        shared.destination = url?.path
    }

    // MARK: Devices

    func known(_ fingerprint: String) -> KnownDevice? { known.first { $0.fingerprint.caseInsensitiveCompare(fingerprint) == .orderedSame } }

    /// Changes what is remembered about a device.
    func change(_ device: Device, _ change: (inout KnownDevice) -> Void) {
        var known = known(device.fingerprint) ?? KnownDevice(device)
        change(&known)
        Engine.device(known)
    }

    func toggleFavorite(_ device: Device) { change(device) { $0.favorite = !device.favorite } }

    func applyAppearance() {
        NSApp.appearance = switch app.appearance {
        case .system: nil
        case .light: NSAppearance(named: .aqua)
        case .dark: NSAppearance(named: .darkAqua)
        }
    }
}
