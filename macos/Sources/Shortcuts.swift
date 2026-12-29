import AppKit
import SwiftUI

/// The commands of the menus. Each one can have another shortcut.
nonisolated enum Action: String, CaseIterable, Identifiable {
    case addFiles, paste, newMessage, sendToTargets
    case showSend, showReceive, showLink, showHistory, showStatistics
    case search, connect, pair, hide
    var id: Self { self }

    static let file: [Action] = [.addFiles, .paste, .newMessage, .sendToTargets]
    static let pages: [Action] = [.showSend, .showReceive, .showLink, .showHistory, .showStatistics]
    static let devices: [Action] = [.search, .connect, .pair, .hide]

    var title: String {
        switch self {
        case .addFiles: String(localized: "Add Files…")
        case .paste: String(localized: "Add Clipboard Contents")
        case .newMessage: String(localized: "New Message…")
        case .sendToTargets: String(localized: "Send to Chosen Devices")
        case .showSend: String(localized: "Send")
        case .showReceive: String(localized: "Receive")
        case .showLink: String(localized: "Browser Link")
        case .showHistory: String(localized: "History")
        case .showStatistics: String(localized: "Statistics")
        case .search: String(localized: "Search for Devices")
        case .connect: String(localized: "Connect to Address…")
        case .pair: String(localized: "Pair a Device…")
        case .hide: String(localized: "Hide from All Devices")
        }
    }

    var icon: String {
        switch self {
        case .addFiles: "plus"
        case .paste: "document.on.clipboard"
        case .newMessage: "text.bubble"
        case .sendToTargets: "paperplane.fill"
        case .showSend: "paperplane"
        case .showReceive: "tray.and.arrow.down"
        case .showLink: "link"
        case .showHistory: "clock"
        case .showStatistics: "chart.bar"
        case .search: "arrow.clockwise"
        case .connect: "network"
        case .pair: "qrcode"
        case .hide: "eye.slash"
        }
    }

    var standardKey: String {
        switch self {
        case .addFiles: "⌘O"
        case .paste: "⇧⌘V"
        case .newMessage: "⌘N"
        case .sendToTargets: "⌘↩"
        case .showSend: "⌘1"
        case .showReceive: "⌘2"
        case .showLink: "⌘3"
        case .showHistory: "⌘4"
        case .showStatistics: "⌘5"
        case .search: "⌘R"
        case .connect: "⌘K"
        case .pair: "⇧⌘P"
        case .hide: ""
        }
    }

    @MainActor func run(_ model: AppModel) {
        if self != .search && self != .hide { model.openWindow() }
        switch self {
        case .addFiles: model.chooseFiles()
        case .paste: model.paste()
        case .newMessage: model.dialogs.append(.compose(nil))
        case .sendToTargets: model.sendToTargets()
        case .showSend: model.page = .send
        case .showReceive: model.page = .receive
        case .showLink: model.page = .link
        case .showHistory: model.page = .history
        case .showStatistics: model.page = .statistics
        case .search: Engine.refresh(scan: true)
        case .connect: model.dialogs.append(.address)
        case .pair: model.dialogs.append(.pair(nil))
        case .hide: model.preferences.shared.visibility = .hidden
        }
    }
}

/// A menu command with its current shortcut.
struct ActionButton: View {
    let action: Action
    let model: AppModel

    var body: some View {
        Button(action.title, systemImage: action.icon) { action.run(model) }
            .keyboardShortcut(Shortcut(Shortcuts.key(action, model.preferences.app.shortcuts))?.keyboard)
            .disabled(action == .sendToTargets && (model.selection.isEmpty || model.targets?.isEmpty != false))
    }
}

/// Written the way menus show it, such as ⇧⌘P.
nonisolated struct Shortcut: Equatable {
    private static let symbols: [(symbol: Character, flag: NSEvent.ModifierFlags)] = [("⌃", .control), ("⌥", .option), ("⇧", .shift), ("⌘", .command)]
    private static let named: [(key: String, code: Int)] = [
        ("⌫", 51), ("⌦", 117), ("↩", 36), ("←", 123), ("→", 124), ("↓", 125), ("↑", 126), ("F1", 122), ("F2", 120), ("F3", 99), ("F4", 118),
        ("F5", 96), ("F6", 97), ("F7", 98), ("F8", 100), ("F9", 101), ("F10", 109), ("F11", 103), ("F12", 111), ("F13", 105), ("F14", 107),
        ("F15", 113), ("F16", 106), ("F17", 64), ("F18", 79), ("F19", 80), ("F20", 90)
    ]

    var key: String
    var modifiers: NSEvent.ModifierFlags

    init?(_ text: String) {
        var rest = text[...]
        modifiers = []
        for item in Self.symbols where rest.first == item.symbol { modifiers.insert(item.flag); rest = rest.dropFirst() }
        key = String(rest)
        guard key.count == 1 || Self.named.contains(where: { $0.key == key }) else { return nil }
    }

    init?(_ event: NSEvent) {
        modifiers = event.modifierFlags.intersection([.control, .option, .shift, .command])
        if let match = Self.named.first(where: { $0.code == Int(event.keyCode) }) { key = match.key }
        else {
            // The Command layer has Latin letters on keyboards for other scripts.
            guard let typed = event.characters(byApplyingModifiers: .command)?.uppercased(), typed.count == 1,
                  let scalar = typed.unicodeScalars.first, scalar.value > 32, !(0xF700...0xF8FF).contains(scalar.value), scalar.value != 127 else { return nil }
            key = typed
        }
    }

    var text: String { Self.symbols.filter { modifiers.contains($0.flag) }.map { String($0.symbol) }.joined() + key }
    var function: Bool { key.count > 1 }


    /// For the menus of SwiftUI.
    var keyboard: KeyboardShortcut {
        let equivalent: KeyEquivalent = switch key {
        case "⌫": .delete
        case "⌦": .deleteForward
        case "↩": .return
        case "↑": .upArrow
        case "↓": .downArrow
        case "←": .leftArrow
        case "→": .rightArrow
        default:
            if function, let number = Int(key.dropFirst()) { KeyEquivalent(Character(UnicodeScalar(NSF1FunctionKey + number - 1)!)) }
            else { KeyEquivalent(Character(key.lowercased())) }
        }
        var flags: EventModifiers = []
        for (flag, value) in [(NSEvent.ModifierFlags.control, EventModifiers.control), (.option, .option), (.shift, .shift), (.command, .command)] where modifiers.contains(flag) {
            flags.insert(value)
        }
        return KeyboardShortcut(equivalent, modifiers: flags, localization: .custom)
    }
}

/// Only changes from the defaults are stored. An empty shortcut means none.
nonisolated enum Shortcuts {
    /// Standard commands, and ⇧⌘/ for the search field in the Help menu.
    private static let reserved = ["⇧⌘/", "⌘Q", "⌘W", "⌘H", "⌥⌘H", "⌘M", "⌘X", "⌘C", "⌘V", "⌘A", "⌘Z", "⇧⌘Z", "⌘,", "⌃⌘F", "⌃⌘S"]

    /// A default gives way when the user has assigned the same shortcut to another action.
    static func key(_ action: Action, _ changes: [String: String]) -> String {
        changes[action.rawValue] ?? (changes.values.contains(action.standardKey) ? "" : action.standardKey)
    }

    static func owner(_ shortcut: Shortcut, _ changes: [String: String]) -> Action? { Action.allCases.first { key($0, changes) == shortcut.text } }

    /// The reason why the shortcut cannot be used.
    static func problem(_ shortcut: Shortcut) -> String? {
        if reserved.contains(shortcut.text) { return String(localized: "\(shortcut.text) is reserved. Choose another shortcut.") }
        let functionKey = shortcut.function && shortcut.key.first == "F"
        if functionKey || !shortcut.modifiers.isDisjoint(with: [.command, .control]) { return nil }
        return String(localized: "Include ⌘ or ⌃ in the shortcut, or use a function key.")
    }

    /// Any other action that uses the shortcut loses it.
    static func set(_ action: Action, _ text: String, in changes: [String: String]) -> [String: String] {
        var result = [String: String]()
        for item in Action.allCases {
            let current = item == action ? text : key(item, changes)
            let value = item != action && !current.isEmpty && current == text ? "" : current
            if value != item.standardKey { result[item.rawValue] = value }
        }
        return result
    }

    static func valid(_ changes: [String: String]) -> Bool {
        let used = changes.values.filter { !$0.isEmpty }
        return used.allSatisfy { Shortcut($0) != nil } && Set(used).count == used.count && changes.keys.allSatisfy { Action(rawValue: $0) != nil }
    }
}

struct ShortcutSettings: View {
    @Environment(Preferences.self) private var preferences
    @State private var recording: Action?
    @State private var monitor: Any?
    @State private var conflict: (action: Action, shortcut: Shortcut, owner: Action)?
    @State private var problem = ""
    @State private var hovered: Action?

    var body: some View {
        Section("Files") { ForEach(Action.file, content: row) }
        Section("Pages") { ForEach(Action.pages, content: row) }
        Section("Devices") { ForEach(Action.devices, content: row) }
        Section {
            HStack {
                Spacer()
                Button("Restore Defaults") { stop(); preferences.app.shortcuts = [:] }.disabled(preferences.app.shortcuts.isEmpty)
            }
        }
        .onDisappear(perform: stop)
        .alert("Replace the shortcut?", isPresented: Binding(get: { conflict != nil }, set: { if !$0 { conflict = nil } }), presenting: conflict) { item in
            Button("Replace", role: .destructive) { assign(item.action, item.shortcut.text) }
            Button("Cancel", role: .cancel) {}
        } message: { item in
            Text("\(item.shortcut.text) is already used for “\(item.owner.title)”, which will no longer have a shortcut.")
        }
        .alert("Shortcut", isPresented: Binding(get: { !problem.isEmpty }, set: { if !$0 { problem = "" } })) {
            Button("Close") {}
        } message: { Text(problem) }
    }

    private func row(_ action: Action) -> some View {
        let key = Shortcuts.key(action, preferences.app.shortcuts)
        return LabeledContent(action.title) {
            HStack(spacing: 6) {
                if key != action.standardKey, let standard = Shortcut(action.standardKey) {
                    icon("arrow.uturn.backward.circle.fill", String(localized: "Restore default shortcut"), action) { request(action, standard) }
                }
                if !key.isEmpty { icon("xmark.circle.fill", String(localized: "Remove shortcut"), action) { stop(); assign(action, "") } }
                Button { recording == action ? stop() : record(action) } label: {
                    Text(recording == action ? String(localized: "Press a shortcut…") : key.isEmpty ? String(localized: "Add shortcut") : key)
                        .foregroundStyle(recording == action ? AnyShapeStyle(.tint) : key.isEmpty ? AnyShapeStyle(.secondary) : AnyShapeStyle(.primary))
                        .frame(minWidth: 56)
                }
                .accessibilityLabel(key.isEmpty ? String(localized: "Add shortcut") : key)
            }
        }
        .onHover { inside in if inside { hovered = action } else if hovered == action { hovered = nil } }
    }

    /// Shown under the pointer, like the buttons in macOS lists. VoiceOver always finds them.
    private func icon(_ name: String, _ title: String, _ action: Action, run: @escaping () -> Void) -> some View {
        Button(action: run) { Image(systemName: name) }
            .buttonStyle(.plain).foregroundStyle(.secondary).help(title).opacity(hovered == action ? 1 : 0).accessibilityLabel(title)
    }

    private func record(_ action: Action) {
        stop()
        recording = action
        monitor = NSEvent.addLocalMonitorForEvents(matching: [.keyDown, .leftMouseDown]) { event in
            guard event.type == .keyDown else { DispatchQueue.main.async { if recording == action { stop() } }; return event }
            stop()
            // Escape without modifiers cancels.
            if event.keyCode == 53 { return nil }
            if let shortcut = Shortcut(event) { request(action, shortcut) } else { problem = String(localized: "This key cannot be used as a shortcut.") }
            return nil
        }
    }

    private func stop() {
        if let monitor { NSEvent.removeMonitor(monitor) }
        monitor = nil
        recording = nil
    }

    private func request(_ action: Action, _ shortcut: Shortcut) {
        if let reason = Shortcuts.problem(shortcut) { problem = reason }
        else if let owner = Shortcuts.owner(shortcut, preferences.app.shortcuts), owner != action { conflict = (action, shortcut, owner) }
        else { assign(action, shortcut.text) }
    }

    private func assign(_ action: Action, _ text: String) { preferences.app.shortcuts = Shortcuts.set(action, text, in: preferences.app.shortcuts) }
}
