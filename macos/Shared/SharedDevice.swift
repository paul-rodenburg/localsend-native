import Foundation

/// A favorite or paired device, as the app shows it to its widgets. The app writes the list to preferences that both may use.
nonisolated struct SharedDevice: Codable, Hashable, Identifiable, Sendable {
    var id: String
    var name: String
    var symbol: String
    var online: Bool

    /// The app chooses files for the device, or sends the ones that are already chosen.
    var link: URL { URL(string: "localsend-native://send?to=\(id)")! }

    private static var defaults: UserDefaults? { UserDefaults(suiteName: "org.localsend.native.shared") }

    static func load() -> [SharedDevice] {
        defaults?.data(forKey: "devices").flatMap { try? JSONDecoder().decode([SharedDevice].self, from: $0) } ?? []
    }

    static func save(_ devices: [SharedDevice]) { defaults?.set(try? JSONEncoder().encode(devices), forKey: "devices") }
}
