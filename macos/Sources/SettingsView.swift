import ServiceManagement
import SwiftUI
import UniformTypeIdentifiers

enum SettingsPage: CaseIterable {
    case general, updates, backup, name, appearance, shortcuts, receiving, sending, devices, visibility, network

    // The sidebar separates these groups with a gap.
    static let groups: [[SettingsPage]] = [[.general, .updates, .backup], [.name, .appearance, .shortcuts], [.receiving, .sending, .devices], [.visibility, .network]]

    var title: String {
        switch self {
        case .general: String(localized: "General")
        case .updates: String(localized: "Updates")
        case .backup: String(localized: "Backup")
        case .name: String(localized: "Device Name")
        case .appearance: String(localized: "Appearance")
        case .shortcuts: String(localized: "Shortcuts")
        case .receiving: String(localized: "Receiving")
        case .sending: String(localized: "Sending")
        case .devices: String(localized: "Devices")
        case .visibility: String(localized: "Visibility")
        case .network: String(localized: "Network")
        }
    }

    var icon: String {
        switch self {
        case .general: "gear"
        case .updates: "arrow.triangle.2.circlepath"
        case .backup: "clock.arrow.trianglehead.counterclockwise.rotate.90"
        case .name: "desktopcomputer"
        case .appearance: "paintpalette.fill"
        case .shortcuts: "keyboard.fill"
        case .receiving: "tray.and.arrow.down.fill"
        case .sending: "paperplane.fill"
        case .devices: "star.fill"
        case .visibility: "eye.fill"
        case .network: "network"
        }
    }

    /// The part of the square that the icon fills. Round icons can be larger than wide ones, as in System Settings.
    var fill: Double {
        switch self {
        case .general: 0.75
        case .network: 0.7
        case .updates, .backup: 0.68
        default: 0.65
        }
    }

    var color: Color {
        switch self {
        case .general, .shortcuts: .gray
        case .name, .backup: .teal
        case .appearance: .purple
        case .receiving: .green
        case .updates, .sending, .network: .blue
        case .devices: .orange
        case .visibility: .indigo
        }
    }

    var summary: String {
        switch self {
        case .general: String(localized: "Choose how LocalSend works with macOS.")
        case .updates: String(localized: "Get new versions and read what changed.")
        case .backup: String(localized: "Save your settings and devices, or move them to another computer.")
        case .name: String(localized: "Choose the name that other devices see.")
        case .appearance: String(localized: "Choose how LocalSend looks.")
        case .shortcuts: String(localized: "Choose the keys for the commands in the menus.")
        case .receiving: String(localized: "Choose who can send you files and where they go.")
        case .sending: String(localized: "Choose what happens when you send files.")
        case .devices: String(localized: "Devices you know. They are recognized by their certificate, not by their name.")
        case .visibility: String(localized: "Choose who can find this Mac, and make exceptions for a network.")
        case .network: String(localized: "Change how this Mac connects to devices nearby.")
        }
    }

    /// The settings on the page, for the search.
    var settings: [String] {
        switch self {
        case .general: [String(localized: "Open at login"), String(localized: "Start without a window at login"), String(localized: "Show in the menu bar"),
                        String(localized: "Keep running when the window closes"), String(localized: "Notify me in the background"), String(localized: "Share menu"), String(localized: "Language")]
        case .updates: [String(localized: "Automatic updates"), String(localized: "Prereleases"), String(localized: "Release notes"), String(localized: "Earlier versions")]
        case .backup: [String(localized: "Save a backup"), String(localized: "Restore a backup")]
        case .name: NameSource.allCases.map(\.title)
        case .appearance: [String(localized: "Theme"), String(localized: "Light"), String(localized: "Dark")]
        case .shortcuts: Action.allCases.map(\.title)
        case .receiving: [String(localized: "Accept automatically"), String(localized: "Save to"), String(localized: "Require a PIN"), String(localized: "Keep a history"),
                          String(localized: "Verify received files"), String(localized: "A folder for each sender"), String(localized: "Folders by kind"),
                          String(localized: "Add the sender as a Finder tag"), String(localized: "Add photos and videos to Photos")]
        case .sending: [String(localized: "Convert HEIC photos to JPEG"), String(localized: "Create checksums for sent files"), String(localized: "Speed limit"),
                        String(localized: "Send new files automatically")]
        case .devices: [String(localized: "Favorites"), String(localized: "Block"), String(localized: "Pair a device"), String(localized: "Share the clipboard with paired devices")]
        case .visibility: [String(localized: "Who can find this Mac"), String(localized: "Other networks"), String(localized: "Networks")]
        case .network: [String(localized: "Compatibility mode"), String(localized: "Port"), String(localized: "Encryption"), String(localized: "Wait for devices"),
                        String(localized: "Server"), String(localized: "Discovery"), String(localized: "Fingerprint"), String(localized: "Check the connection")]
        }
    }

    func found(_ query: String) -> [String] { settings.filter { $0.localizedCaseInsensitiveContains(query) } }
    func matches(_ query: String) -> Bool { query.isEmpty || title.localizedCaseInsensitiveContains(query) || !found(query).isEmpty }
}

/// Like System Settings, the window has one width and grows in height.
struct SettingsView: View {
    static let width = 760.0
    @Environment(AppModel.self) private var model
    @State private var query = ""
    @State private var visited = [SettingsPage]()
    @State private var next = [SettingsPage]()
    @State private var stepping = false
    @State private var lock: SidebarLock?

    private var page: SettingsPage { model.settingsPage }

    var body: some View {
        NavigationSplitView(columnVisibility: .constant(.all)) {
            List(selection: Binding<SettingsPage?>(get: { page }, set: { if let value = $0 { model.settingsPage = value } })) {
                ForEach(SettingsPage.groups, id: \.self) { group in
                    let visible = group.filter { $0.matches(query) }
                    if !visible.isEmpty { Section { ForEach(visible, id: \.self, content: row) } }
                }
            }
            .overlay { if !SettingsPage.allCases.contains(where: { $0.matches(query) }) { Text("Nothing found.").foregroundStyle(.secondary) } }
            .searchable(text: $query, placement: .sidebar, prompt: "Search")
            .toolbar(removing: .sidebarToggle)
            .navigationSplitViewColumnWidth(230)
        } detail: {
            Form {
                Section { header }
                switch page {
                case .general: GeneralSettings()
                case .updates: UpdateSettings()
                case .backup: BackupSettings()
                case .name: NameSettings()
                case .appearance: AppearanceSettings()
                case .shortcuts: ShortcutSettings()
                case .receiving: ReceivingSettings()
                case .sending: SendingSettings()
                case .devices: DeviceSettings()
                case .visibility: VisibilitySettings()
                case .network: NetworkSettings()
                }
            }
            .formStyle(.grouped).id(page)
            .navigationTitle(page.title)
            .toolbar {
                ToolbarItemGroup(placement: .navigation) {
                    Button("Back", systemImage: "chevron.backward") { step(from: &visited, to: &next) }.disabled(visited.isEmpty)
                    Button("Forward", systemImage: "chevron.forward") { step(from: &next, to: &visited) }.disabled(next.isEmpty)
                }
            }
        }
        .frame(minWidth: Self.width, maxWidth: Self.width, minHeight: 480, maxHeight: .infinity)
        .background(WindowReader { window in
            window.collectionBehavior = .fullScreenNone
            if lock == nil { lock = SidebarLock(window) }
        })
        .onChange(of: query) {
            if !page.matches(query), let first = SettingsPage.groups.joined().first(where: { $0.matches(query) }) { model.settingsPage = first }
        }
        .onChange(of: page) { old, _ in
            if !stepping { visited.append(old); next = [] }
            stepping = false
            // A page opened from a menu may not match the search.
            if !page.matches(query) { query = "" }
        }
    }

    private func step(from source: inout [SettingsPage], to target: inout [SettingsPage]) {
        guard let destination = source.popLast() else { return }
        target.append(page)
        stepping = true
        model.settingsPage = destination
    }

    private func row(_ item: SettingsPage) -> some View {
        let names = query.isEmpty ? [] : item.found(query).prefix(3)
        return Label {
            VStack(alignment: .leading, spacing: 1) {
                Text(item.title)
                if !names.isEmpty { Text(names.joined(separator: ", ")).font(.caption).foregroundStyle(.secondary).lineLimit(2) }
            }
        } icon: { SettingsIcon(page: item) }.tag(item)
    }

    private var header: some View {
        VStack(spacing: 2) {
            SettingsIcon(page: page, size: 48).padding(.bottom, 10)
            Text(page.title).font(.title.bold())
            Text(page.summary).foregroundStyle(.secondary).multilineTextAlignment(.center)
        }.frame(maxWidth: .infinity).padding(.top, 14).padding(.bottom, 10).accessibilityElement(children: .combine)
    }
}

/// The rounded, colored icons of System Settings.
private struct SettingsIcon: View {
    let page: SettingsPage
    var size = 20.0

    var body: some View {
        RoundedRectangle(cornerRadius: size * 0.25, style: .continuous).fill(page.color.gradient)
            .overlay {
                Image(systemName: page.icon).resizable().fontWeight(.medium).scaledToFit().foregroundStyle(.white)
                    .frame(width: size * page.fill, height: size * page.fill)
            }
            .frame(width: size, height: size)
            .shadow(color: .black.opacity(0.22), radius: size * 0.03, y: size * 0.02)
            .accessibilityHidden(true)
    }
}

/// Gives access to the window of a view.
private struct WindowReader: NSViewRepresentable {
    let found: (NSWindow) -> Void

    func makeNSView(context: Context) -> NSView {
        let view = NSView()
        Task { if let window = view.window { found(window) } }
        return view
    }

    func updateNSView(_ view: NSView, context: Context) {}
}

/// Dragging the divider must not hide the sidebar. SwiftUI allows it again whenever it updates the split view.
private final class SidebarLock {
    private var observers: [NSKeyValueObservation] = []

    init?(_ window: NSWindow) {
        func split(in view: NSView?) -> NSSplitView? { view as? NSSplitView ?? view?.subviews.lazy.compactMap { split(in: $0) }.first }
        guard let item = (split(in: window.contentView)?.delegate as? NSSplitViewController)?.splitViewItems.first else { return nil }
        // AppKit changes both on the main thread.
        nonisolated(unsafe) let sidebar = item
        observers = [item.observe(\.canCollapse, options: .initial) { _, _ in MainActor.assumeIsolated { if sidebar.canCollapse { sidebar.canCollapse = false } } },
                     item.observe(\.isCollapsed, options: .initial) { _, _ in MainActor.assumeIsolated { if sidebar.isCollapsed { sidebar.isCollapsed = false } } }]
    }
}

// MARK: Pages

private struct GeneralSettings: View {
    @Environment(Preferences.self) private var preferences
    @State private var login = SMAppService.mainApp.status == .enabled
    @State private var error: String?

    var body: some View {
        @Bindable var preferences = preferences
        Section {
            Toggle("Open at login", isOn: Binding(get: { login }, set: setLogin))
            Toggle(isOn: $preferences.app.startHidden) {
                Text("Start without a window at login")
                Text("LocalSend waits in the menu bar and the Dock.")
            }.disabled(!login)
            Toggle(isOn: $preferences.app.menuBar) {
                Text("Show in the menu bar")
                Text("You can drop files on the icon.")
            }
            Toggle(isOn: $preferences.app.keepRunning) {
                Text("Keep running when the window closes")
                Text("Your Mac stays visible to other devices until you quit.")
            }
            Toggle("Notify me in the background", isOn: $preferences.app.notifications)
        }
        Section {
            LabeledContent {
                // macOS leaves the extensions of new apps off until the user turns them on.
                Button("Open System Settings…") { NSWorkspace.shared.open(URL(string: "x-apple.systempreferences:com.apple.ExtensionsPreferences?extensionPointIdentifier=com.apple.share-services")!) }
            } label: { Text("Share menu"); Text("Turn LocalSend on once to send from Finder, Photos and Safari.") }
        }
        LanguageRow()
        .alert("Open at login could not be changed", isPresented: Binding(get: { error != nil }, set: { if !$0 { error = nil } })) {} message: { Text(error ?? "") }
    }

    private func setLogin(_ enabled: Bool) {
        do {
            if enabled { try SMAppService.mainApp.register() } else { try SMAppService.mainApp.unregister() }
        } catch { self.error = error.localizedDescription }
        login = SMAppService.mainApp.status == .enabled
        if enabled, SMAppService.mainApp.status == .requiresApproval { SMAppService.openSystemSettingsLoginItems() }
    }
}

private struct NameSettings: View {
    @Environment(Preferences.self) private var preferences
    @FocusState private var editing: Bool

    var body: some View {
        @Bindable var preferences = preferences
        Section {
            Picker("Name", selection: $preferences.shared.nameSource) {
                ForEach(NameSource.allCases) { Text($0.title).tag($0) }
            }.pickerStyle(.radioGroup)
            switch preferences.shared.nameSource {
            case .computer:
                LabeledContent {
                    Button("Change…") { NSWorkspace.shared.open(URL(string: "x-apple.systempreferences:com.apple.SystemProfiler.AboutExtension")!) }
                } label: {
                    Text(preferences.computerName)
                    Text("Follows the name in System Settings.")
                }
            case .custom:
                TextField("Custom name", text: $preferences.shared.customName, prompt: Text(preferences.computerName)).focused($editing)
            case .random:
                LabeledContent {
                    Button("New Name", systemImage: "arrow.clockwise") { preferences.randomizeName() }
                } label: {
                    Text(preferences.shared.randomName)
                    Text("Does not reveal whose Mac this is.")
                }
            }
        }
        .onChange(of: preferences.shared.nameSource) { editing = preferences.shared.nameSource == .custom }
        Section { LabeledContent("Other devices see", value: preferences.displayName) }
    }
}

private struct AppearanceSettings: View {
    @Environment(Preferences.self) private var preferences

    var body: some View {
        Section {
            LabeledContent("Theme") {
                HStack(spacing: 14) {
                    ForEach(Appearance.allCases) { item in
                        let selected = preferences.app.appearance == item
                        Button { preferences.app.appearance = item } label: {
                            VStack(spacing: 5) {
                                sample(item).clipShape(.rect(cornerRadius: 7))
                                    .overlay { RoundedRectangle(cornerRadius: 7).strokeBorder(.separator) }
                                    .padding(3)
                                    .overlay { if selected { RoundedRectangle(cornerRadius: 10).strokeBorder(.tint, lineWidth: 3) } }
                                Text(item.title).font(.callout).fontWeight(selected ? .semibold : .regular)
                            }
                        }
                        .buttonStyle(.plain).accessibilityLabel(item.title).accessibilityAddTraits(selected ? .isSelected : [])
                    }
                }
            }.padding(.vertical, 4)
        }
    }

    /// The small windows under Appearance in System Settings.
    @ViewBuilder private func sample(_ item: Appearance) -> some View {
        switch item {
        case .light: window(dark: false)
        case .dark: window(dark: true)
        case .system: window(dark: false).overlay { window(dark: true).mask(alignment: .trailing) { Rectangle().frame(width: 34) } }
        }
    }

    private func window(dark: Bool) -> some View {
        ZStack(alignment: .topLeading) {
            LinearGradient(colors: dark ? [.teal.mix(with: .black, by: 0.5), .black] : [.mint.opacity(0.6), .teal.opacity(0.7)], startPoint: .top, endPoint: .bottom)
            VStack(alignment: .leading, spacing: 4) {
                HStack(spacing: 2) { ForEach([Color.red, .yellow, .green], id: \.self) { Circle().fill($0).frame(width: 4, height: 4) } }
                Capsule().fill(.tint).frame(width: 26, height: 4)
                Capsule().fill(Color.gray.opacity(0.5)).frame(width: 36, height: 3)
            }
            .padding(5).frame(width: 56, height: 36, alignment: .topLeading)
            .background(dark ? Color(white: 0.17) : .white, in: .rect(cornerRadius: 4))
            .offset(x: 12, y: 10)
        }.frame(width: 68, height: 44)
    }
}

private struct ReceivingSettings: View {
    @Environment(Preferences.self) private var preferences

    var body: some View {
        @Bindable var preferences = preferences
        Section {
            Picker(selection: $preferences.shared.accept) {
                ForEach(AutoAccept.allCases) { Text($0.title).tag($0) }
            } label: { Text("Accept automatically"); Text(preferences.shared.accept.summary) }
            PINRows()
        }
        Section {
            DestinationRow()
            Toggle(isOn: $preferences.shared.senderFolders) { Text("A folder for each sender"); Text("Files go to a folder with the name of the device.") }
        }
        Section {
            ForEach(FileKind.allCases) { kind in
                let rule = preferences.shared.folderRules.first { $0.kind == kind }
                FolderRow(title: LocalizedStringKey(kind.title), path: rule?.folder, standard: "Same as other files") { url in
                    preferences.shared.folderRules.removeAll { $0.kind == kind }
                    if let url { preferences.shared.folderRules.append(FolderRule(kind: kind, folder: url.path)) }
                }
            }
        } header: { Text("Folders by kind") }
        Section {
            Toggle(isOn: $preferences.app.finderTags) { Text("Add the sender as a Finder tag"); Text("Finds everything from one device, also in Spotlight.") }
            Toggle(isOn: $preferences.app.importPhotos) { Text("Add photos and videos to Photos"); Text("The files also stay in their folder.") }
            Toggle(isOn: $preferences.shared.keepHistory) { Text("Keep a history"); Text("Of files and messages that you send and receive.") }
            Toggle(isOn: $preferences.shared.verifyChecksums) { Text("Verify received files"); Text("Applies when the sender provides checksums.") }
        }
    }
}

private struct SendingSettings: View {
    @Environment(AppModel.self) private var model
    @Environment(Preferences.self) private var preferences

    var body: some View {
        @Bindable var preferences = preferences
        Section {
            Toggle(isOn: $preferences.shared.convertPhotos) {
                Text("Convert HEIC photos to JPEG")
                Text("For devices that cannot open photos from an iPhone. Your own files do not change.")
            }
            Toggle(isOn: $preferences.shared.createChecksums) {
                Text("Create checksums for sent files")
                Text("Lets the other device verify them. Reads every file twice, so large transfers start later.")
            }
            Picker(selection: $preferences.shared.speedLimit) {
                Text("Unlimited").tag(0)
                ForEach(limits, id: \.self) { Text("\(bytes(Int64($0) * 1000))/s").tag($0) }
            } label: { Text("Speed limit"); Text("For sending and receiving together, so that others can use the network, too.") }
        }
        Section {
            Toggle(isOn: Binding(get: { preferences.shared.watch != nil }, set: watch)) {
                Text("Send new files automatically")
                Text("Files that appear in a folder are sent to one device. They wait when it is not nearby.")
            }.disabled(targets.isEmpty)
            if let watch = preferences.shared.watch {
                LabeledContent {
                    Button("Change…") { if let url = FolderRow.choose() { preferences.shared.watch?.folder = url.path } }
                } label: {
                    Text("Folder")
                    Text(abbreviated(watch.folder)).lineLimit(1).truncationMode(.middle)
                    if !FileManager.default.isReadableFile(atPath: watch.folder) { Text("This folder is not available. Choose it again.").foregroundStyle(.orange) }
                }
                Picker("Send to", selection: Binding(get: { watch.fingerprint }, set: { preferences.shared.watch?.fingerprint = $0 })) {
                    ForEach(targets, id: \.id) { Text($0.name).tag($0.id) }
                }
            } else if targets.isEmpty { Text("Make a device a favorite first.").foregroundStyle(.secondary) }
        }
    }

    private var limits: [Int] {
        let standard = [500, 1000, 2000, 5000, 10_000, 25_000, 50_000]
        let current = preferences.shared.speedLimit
        return current == 0 || standard.contains(current) ? standard : (standard + [current]).sorted()
    }

    /// Only favorites can be found again later.
    private var targets: [(id: String, name: String)] {
        var list = preferences.known.filter { ($0.favorite || $0.paired) && !$0.blocked }.map { (id: $0.id, name: $0.name) }
        if let watch = preferences.shared.watch, !list.contains(where: { $0.id == watch.fingerprint }) {
            list.append((watch.fingerprint, preferences.known(watch.fingerprint)?.name ?? String(localized: "Unknown device")))
        }
        return list
    }

    private func watch(_ enabled: Bool) {
        guard enabled else { preferences.shared.watch = nil; return }
        guard let target = targets.first, let url = FolderRow.choose() else { return }
        preferences.shared.watch = Watch(folder: url.path, fingerprint: target.id)
    }
}

private struct VisibilitySettings: View {
    @Environment(AppModel.self) private var model
    @Environment(Preferences.self) private var preferences

    var body: some View {
        @Bindable var preferences = preferences
        Section {
            Picker(selection: $preferences.shared.visibility) {
                ForEach(Visibility.allCases) { Text($0.title).tag($0) }
            } label: { Text("Who can find this Mac"); Text(preferences.shared.visibility.summary) }
        }
        Section {
            Picker(selection: $preferences.shared.newNetworks) {
                Text("Same as above").tag(Visibility?.none)
                ForEach(Visibility.allCases) { Text($0.title).tag(Optional($0)) }
            } label: { Text("Other networks"); Text("Applies to all networks that are not in the list below, such as public Wi-Fi.") }
            ForEach($preferences.shared.networkRules) { $rule in
                HStack {
                    TextField("Name", text: $rule.name).labelsHidden().textFieldStyle(.plain)
                    if rule.id == model.network?.id { Text("Connected").font(.caption).foregroundStyle(.secondary) }
                    Picker("Visibility", selection: $rule.visibility) { ForEach(Visibility.allCases) { Text($0.title).tag($0) } }.labelsHidden().fixedSize()
                    Button("Remove", systemImage: "minus.circle") { preferences.shared.networkRules.removeAll { $0.id == rule.id } }
                        .labelStyle(.iconOnly).buttonStyle(.borderless).help("Remove")
                }
            }
            if let network = model.network, !preferences.shared.networkRules.contains(where: { $0.id == network.id }) {
                LabeledContent {
                    Button("Add") { preferences.shared.networkRules.append(NetworkRule(id: network.id, name: network.name, visibility: .everyone)) }
                } label: { Text(network.name); Text("The network that this Mac uses now. It is recognized by its router.") }
            }
        } header: { Text("Networks") }
    }
}

private struct BackupSettings: View {
    @Environment(AppModel.self) private var model
    @Environment(Preferences.self) private var preferences
    @State private var restoring: URL?

    var body: some View {
        Section {
            LabeledContent {
                Button("Save…", action: save)
            } label: { Text("Save a backup"); Text("Contains your settings and devices, and also your PIN. The history stays on this Mac.") }
            LabeledContent {
                Button("Restore…", action: choose)
            } label: { Text("Restore a backup"); Text("Backups of the Windows app work, too.") }
        }
        .confirmationDialog("Replace your current settings?", isPresented: Binding(get: { restoring != nil }, set: { if !$0 { restoring = nil } }), presenting: restoring) { url in
            Button("Restore", role: .destructive) { Engine.restore(url.path) }
        } message: { _ in Text("All settings and devices are replaced by those in the backup.") }
        if let notice = model.notice { Section { Text(notice.text) } }
    }

    private func save() {
        let panel = NSSavePanel()
        panel.allowedContentTypes = [.json]
        panel.nameFieldStringValue = String(localized: "LocalSend backup") + ".json"
        guard panel.runModal() == .OK, let url = panel.url else { return }
        preferences.flush()
        Engine.backup(url.path, app: preferences.app)
    }

    private func choose() {
        let panel = NSOpenPanel()
        panel.allowedContentTypes = [.json]
        if panel.runModal() == .OK { restoring = panel.url }
    }
}

/// macOS picks the language from its own settings. This choice only applies to LocalSend.
private struct LanguageRow: View {
    @State private var choice = (UserDefaults.standard.persistentDomain(forName: Bundle.main.bundleIdentifier ?? "")?["AppleLanguages"] as? [String])?.first ?? ""
    @State private var changed = false
    private let available = Bundle.main.localizations.filter { $0 != "Base" }

    var body: some View {
        Section {
            Picker("Language", selection: $choice) {
                Text("Same as macOS").tag("")
                ForEach(names, id: \.code) { Text($0.name).tag($0.code) }
            }
            .onChange(of: choice) {
                UserDefaults.standard.set(choice.isEmpty ? nil : [choice], forKey: "AppleLanguages")
                changed = true
            }
            if changed {
                LabeledContent("The language changes when LocalSend starts again.") { Button("Restart LocalSend", action: restart).disabled(!AppModel.shared.active.isEmpty) }
            }
        }
    }

    private var names: [(code: String, name: String)] {
        available.map { ($0, (Locale(identifier: $0).localizedString(forIdentifier: $0) ?? $0).localizedCapitalized) }.sorted { $0.1 < $1.1 }
    }

    private func restart() {
        let configuration = NSWorkspace.OpenConfiguration()
        configuration.createsNewApplicationInstance = true
        NSWorkspace.shared.openApplication(at: Bundle.main.bundleURL, configuration: configuration) { _, _ in Task { @MainActor in NSApp.terminate(nil) } }
    }
}

private struct NetworkSettings: View {
    @Environment(AppModel.self) private var model
    @Environment(Preferences.self) private var preferences
    @State private var port = 0

    var body: some View {
        @Bindable var preferences = preferences
        Section {
            Toggle(isOn: $preferences.shared.compatibility) {
                Text("Compatibility mode")
                Text("Sending and receiving always work with the original LocalSend app. Turn this on to never use anything else, not even between native apps. Interrupted transfers, pairing and the shared clipboard then stop working.")
            }
        }
        Section {
            TextField(value: $port, format: .number.grouping(.never)) {
                Text("Port")
                if preferences.shared.port != SharedSettings.defaultPort { Text("Some devices only find this Mac on the default port \(String(SharedSettings.defaultPort)).") }
            }
            .onSubmit(applyPort).onAppear { port = preferences.shared.port }.onDisappear(perform: applyPort)
            .onChange(of: preferences.shared.port) { port = preferences.shared.port }
            Toggle(isOn: $preferences.shared.encryption) {
                Text("Encryption")
                Text(preferences.shared.encryption ? "Files are encrypted and devices prove their identity." : "Others on this network can read your files, and favorites are not recognized.")
            }
            Picker("Wait for devices", selection: $preferences.shared.discoveryTimeout) {
                ForEach([500, 1000, 2000, 5000], id: \.self) { Text("\((Double($0) / 1000).formatted()) s").tag($0) }
            }
        }
        Section { LabeledContent("Check the connection") { Button("Check…") { model.openWindow(); model.dialogs.append(.check) } } }
        if let status = model.status {
            Section("Status") {
                LabeledContent("Server", value: status.error ?? String(localized: "Running on port \(String(status.port))"))
                LabeledContent("Discovery", value: status.multicast ? String(localized: "Listening") : String(localized: "Not available"))
                LabeledContent("Fingerprint") { Text(status.fingerprint).font(.caption.monospaced()).textSelection(.enabled).multilineTextAlignment(.trailing) }
            }
        }
    }

    private func applyPort() {
        guard (1024...65535).contains(port) else { port = preferences.shared.port; return }
        if port != preferences.shared.port { preferences.shared.port = port }
    }
}
