import AppIntents
import AppKit
import UniformTypeIdentifiers

// The actions for the Shortcuts app, Siri and Spotlight.

/// A device in a shortcut.
struct DeviceEntity: AppEntity {
    static let typeDisplayRepresentation = TypeDisplayRepresentation(name: "Device")
    static let defaultQuery = DeviceQuery()

    let id: String
    let name: String
    let symbol: String

    var displayRepresentation: DisplayRepresentation { DisplayRepresentation(title: "\(name)", image: .init(systemName: symbol)) }
}

struct DeviceQuery: EntityStringQuery {
    /// The app may have been started for this question, and then needs a moment to find devices.
    @MainActor private func devices() async -> [DeviceEntity] {
        for _ in 0..<30 where AppModel.shared.devices.isEmpty { try? await Task.sleep(for: .milliseconds(100)) }
        return AppModel.shared.devices.map { DeviceEntity(id: $0.id, name: $0.name, symbol: $0.symbol) }
    }

    func entities(for identifiers: [String]) async throws -> [DeviceEntity] { await devices().filter { identifiers.contains($0.id) } }
    func entities(matching text: String) async throws -> [DeviceEntity] { await devices().filter { $0.name.localizedCaseInsensitiveContains(text) } }
    func suggestedEntities() async throws -> [DeviceEntity] { await devices() }
}

enum SendError: Error, CustomLocalizedStringResourceConvertible {
    case gone(String), empty
    var localizedStringResource: LocalizedStringResource {
        switch self {
        case let .gone(name): "\(name) is not nearby. Make it a favorite to send when it is back."
        case .empty: "There is nothing to send."
        }
    }
}

extension AppModel {
    /// Sends without showing the window.
    func send(_ items: [SendItem], to entity: DeviceEntity) throws {
        guard !items.isEmpty else { throw SendError.empty }
        guard let device = device(entity.id) else { throw SendError.gone(entity.name) }
        send(items, to: [device])
    }
}

struct SendFilesIntent: AppIntent {
    static let title: LocalizedStringResource = "Send Files"
    static let description = IntentDescription("Sends files to a nearby device. A favorite that is away gets them later.")

    @Parameter(title: "Files", supportedContentTypes: [.item]) var files: [IntentFile]
    @Parameter(title: "Device") var device: DeviceEntity

    static var parameterSummary: some ParameterSummary { Summary("Send \(\.$files) to \(\.$device)") }

    func perform() async throws -> some IntentResult & ProvidesDialog {
        // Shortcuts removes its files when the action ends, so the app needs its own.
        let folder = URL.temporaryDirectory.appending(path: "Shortcuts/\(UUID().uuidString)")
        try FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)
        var items: [SendItem] = []
        for file in files {
            let url = folder.appending(path: (file.filename as NSString).lastPathComponent)
            if let source = file.fileURL {
                let access = source.startAccessingSecurityScopedResource()
                defer { if access { source.stopAccessingSecurityScopedResource() } }
                try FileManager.default.copyItem(at: source, to: url)
            } else { try file.data.write(to: url) }
            items.append(SendItem(content: .file(url)))
        }
        try await AppModel.shared.send(items, to: device)
        return .result(dialog: "Sending to \(device.name)")
    }
}

struct SendTextIntent: AppIntent {
    static let title: LocalizedStringResource = "Send Text"
    static let description = IntentDescription("Sends a message or a link to a nearby device.")

    @Parameter(title: "Text", inputOptions: String.IntentInputOptions(multiline: true)) var text: String
    @Parameter(title: "Device") var device: DeviceEntity

    static var parameterSummary: some ParameterSummary { Summary("Send \(\.$text) to \(\.$device)") }

    func perform() async throws -> some IntentResult & ProvidesDialog {
        try await AppModel.shared.send(text.isEmpty ? [] : [SendItem(content: .text(text), size: Int64(text.utf8.count))], to: device)
        return .result(dialog: "Sending to \(device.name)")
    }
}

enum VisibilityOption: String, AppEnum {
    case everyone, favorites, hidden
    static let typeDisplayRepresentation = TypeDisplayRepresentation(name: "Visibility")
    static let caseDisplayRepresentations: [VisibilityOption: DisplayRepresentation] = [.everyone: "Everyone", .favorites: "Favorites", .hidden: "Nobody"]
}

struct SetVisibilityIntent: AppIntent {
    static let title: LocalizedStringResource = "Set Visibility"
    static let description = IntentDescription("Chooses who can find this Mac. A Focus or a time of day can do this in Shortcuts.")

    @Parameter(title: "Visible to") var visibility: VisibilityOption

    static var parameterSummary: some ParameterSummary { Summary("Make this Mac visible to \(\.$visibility)") }

    @MainActor func perform() async throws -> some IntentResult {
        AppModel.shared.preferences.shared.visibility = Visibility(rawValue: visibility.rawValue)!
        return .result()
    }
}

struct LocalSendShortcuts: AppShortcutsProvider {
    static var appShortcuts: [AppShortcut] {
        AppShortcut(intent: SendFilesIntent(), phrases: ["Send files with \(.applicationName)"], shortTitle: "Send Files", systemImageName: "paperplane")
        AppShortcut(intent: SendTextIntent(), phrases: ["Send text with \(.applicationName)"], shortTitle: "Send Text", systemImageName: "text.bubble")
        AppShortcut(intent: SetVisibilityIntent(), phrases: ["Set the visibility of \(.applicationName)"], shortTitle: "Set Visibility", systemImageName: "eye")
    }
}
