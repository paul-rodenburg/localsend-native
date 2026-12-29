import SwiftUI

struct ReceiveView: View {
    @Environment(AppModel.self) private var model
    @Environment(Preferences.self) private var preferences

    var body: some View {
        @Bindable var preferences = preferences
        Form {
            Section { hero }
            Section {
                Picker(selection: $preferences.shared.accept) {
                    ForEach(AutoAccept.allCases) { Text($0.title).tag($0) }
                } label: {
                    Text("Accept automatically")
                    Text(preferences.shared.accept.summary)
                }.pickerStyle(.segmented)
                VisibilityRow()
                DestinationRow()
                PINRows()
            }
            if let status = model.status, !status.addresses.isEmpty {
                Section("This Mac's addresses") {
                    ForEach(status.addresses, id: \.self) { address in
                        LabeledContent {
                            Button("Copy", systemImage: "document.on.document") { copyToPasteboard(address) }.labelStyle(.iconOnly).buttonStyle(.borderless).help("Copy")
                        } label: { Text(address).monospaced().textSelection(.enabled) }
                    }
                }
            }
        }
        .formStyle(.grouped).frame(maxWidth: 700).frame(maxWidth: .infinity)
        .navigationTitle("Receive").navigationSubtitle("")
        .toolbar {
            Button("Open Folder", systemImage: "folder") { NSWorkspace.shared.open(preferences.destination) }
                .help("Open \(preferences.destination.lastPathComponent)")
        }
    }

    private func readiness(_ online: Bool) -> String {
        guard online else { return String(localized: "Other devices cannot reach this Mac") }
        return switch model.visibility {
        case .everyone: String(localized: "Ready to receive from devices on this network")
        case .favorites: String(localized: "Ready to receive from your favorites")
        case .hidden: String(localized: "Hidden from other devices")
        }
    }

    private var hero: some View {
        let online = model.status != nil && model.status?.error == nil
        return VStack(spacing: 12) {
            Radar(active: online && model.visibility != .hidden).frame(width: 132, height: 132)
            VStack(spacing: 3) {
                Text(preferences.displayName).font(.largeTitle.bold()).lineLimit(1).minimumScaleFactor(0.6)
                Text(readiness(online)).foregroundStyle(.secondary)
                if model.status?.encryption == false { Text("Encryption is off.").foregroundStyle(.orange) }
            }
        }
        .frame(maxWidth: .infinity).padding(.vertical, 14)
    }
}

/// The LocalSend mark. Its ring turns while this Mac can be found.
private struct Radar: View {
    let active: Bool
    @Environment(\.accessibilityReduceMotion) private var reduceMotion

    var body: some View {
        TimelineView(.animation(minimumInterval: 1 / 30, paused: !active || reduceMotion)) { context in
            let time = active && !reduceMotion ? context.date.timeIntervalSinceReferenceDate : 0
            ZStack {
                ForEach(0..<2, id: \.self) { wave in
                    let phase = (time / 4 + Double(wave) / 2).truncatingRemainder(dividingBy: 1)
                    Circle().stroke(.tint.opacity(active && !reduceMotion ? 0.35 * (1 - phase) : 0), lineWidth: 1.5).scaleEffect(0.7 + 0.45 * phase)
                }
                ForEach(0..<8, id: \.self) { index in
                    Circle().trim(from: 0.455, to: 0.545).stroke(.tint, style: StrokeStyle(lineWidth: 9, lineCap: .round))
                        .padding(18).rotationEffect(.degrees(Double(index) * 45 + time * 12))
                }
                Circle().fill(.tint).padding(39)
            }
        }
        .tint(active ? Color.accentColor : .secondary).accessibilityHidden(true)
    }
}

struct VisibilityRow: View {
    @Environment(AppModel.self) private var model
    @Environment(Preferences.self) private var preferences

    var body: some View {
        @Bindable var preferences = preferences
        Picker(selection: $preferences.shared.visibility) {
            ForEach(Visibility.allCases) { Text($0.title).tag($0) }
        } label: {
            Text("Who can find this Mac")
            if model.visibility != preferences.shared.visibility, let network = model.network {
                Text("This network has its own rule: \(model.visibility.title) (\(network.name)).")
            } else { Text(preferences.shared.visibility.summary) }
        }
    }
}

/// Picks a folder, and warns when the sandbox no longer allows it.
struct FolderRow: View {
    let title: LocalizedStringKey
    let path: String?
    /// What `nil` means.
    let standard: LocalizedStringKey
    let change: (URL?) -> Void

    var body: some View {
        LabeledContent {
            Menu("Change") {
                Button("Choose Folder…") { if let url = Self.choose() { change(url) } }
                if path != nil { Button(standard) { change(nil) } }
            }.fixedSize()
        } label: {
            Text(title)
            if let path {
                Text(abbreviated(path)).lineLimit(1).truncationMode(.middle).help(path)
                if !FileAccess.writable(path) { Text("This folder is not available. Choose it again. Until then, files go to Downloads.").foregroundStyle(.orange) }
            } else { Text(standard) }
        }
    }

    static func choose() -> URL? {
        let panel = NSOpenPanel()
        panel.canChooseFiles = false
        panel.canChooseDirectories = true
        panel.canCreateDirectories = true
        panel.prompt = String(localized: "Choose")
        guard panel.runModal() == .OK, let url = panel.url else { return nil }
        FileAccess.keep(folder: url)
        return url
    }
}

struct DestinationRow: View {
    @Environment(Preferences.self) private var preferences
    var body: some View { FolderRow(title: "Save to", path: preferences.shared.destination, standard: "Downloads") { preferences.setDestination($0) } }
}

struct PINRows: View {
    @Environment(Preferences.self) private var preferences

    var body: some View {
        @Bindable var preferences = preferences
        Toggle(isOn: $preferences.shared.requirePin) {
            Text("Require a PIN")
            Text("Senders have to enter it before you see their request.")
        }
        .onChange(of: preferences.shared.requirePin) {
            if preferences.shared.requirePin && preferences.shared.pin.isEmpty { preferences.shared.pin = String(format: "%06d", Int.random(in: 0...999_999)) }
        }
        if preferences.shared.requirePin { TextField("PIN", text: $preferences.shared.pin).monospacedDigit() }
    }
}
