import SwiftUI

/// Everything the user can decide about one device.
struct DeviceEditor: View {
    @State var device: KnownDevice
    let close: () -> Void

    private enum Accept: Hashable { case standard, always, ask }

    var body: some View {
        VStack(spacing: 0) {
            Form {
                Section {
                    HStack(spacing: 14) {
                        Image(systemName: device.symbol).font(.system(size: 26, weight: .medium)).foregroundStyle(.tint)
                            .frame(width: 56, height: 56).background(.tint.opacity(0.14), in: .circle).accessibilityHidden(true)
                        VStack(alignment: .leading, spacing: 2) {
                            Text(device.name).font(.title3.bold()).lineLimit(1)
                            Text([device.model, device.address?.host].compactMap(\.self).joined(separator: " · ")).foregroundStyle(.secondary)
                        }
                    }
                    TextField("Name", text: $device.nickname, prompt: Text(device.alias))
                    Picker("Icon", selection: $device.icon) {
                        Text("Automatic").tag("")
                        ForEach(DeviceSymbol.allCases) { Label($0.title, systemImage: $0.system).tag($0.rawValue) }
                    }
                }
                Section {
                    Toggle(isOn: $device.favorite) { Text("Favorite"); Text("Always listed. Files wait until the device is nearby.") }.disabled(device.blocked)
                    Picker(selection: accept) {
                        Text("Same as for others").tag(Accept.standard)
                        Text("Always").tag(Accept.always)
                        Text("Ask every time").tag(Accept.ask)
                    } label: { Text("Accept files") }.disabled(device.blocked)
                    FolderRow(title: "Save to", path: device.folder, standard: "Same as for others") { device.folder = $0?.path }.disabled(device.blocked)
                }
                Section {
                    Toggle(isOn: $device.blocked) { Text("Block"); Text("The device disappears here, and everything it sends is declined.") }
                    if device.paired { Button("Unpair") { device.paired = false } }
                }
            }
            .formStyle(.grouped).scrollBounceBehavior(.basedOnSize)
            HStack {
                Button("Cancel", role: .cancel) { close() }.keyboardShortcut(.cancelAction)
                Button("Save") { Engine.device(device); close() }.keyboardShortcut(.defaultAction)
            }.controlSize(.large).buttonSizing(.flexible).padding(20)
        }.frame(width: 460, height: 540)
    }

    private var accept: Binding<Accept> {
        Binding { device.accept.map { $0 ? .always : .ask } ?? .standard } set: { device.accept = $0 == .standard ? nil : $0 == .always }
    }
}

/// The devices that the user decided something about.
struct DeviceSettings: View {
    @Environment(AppModel.self) private var model
    @Environment(Preferences.self) private var preferences
    @State private var edited: KnownDevice?

    var body: some View {
        Section {
            if preferences.known.isEmpty {
                ContentUnavailableView("No devices", systemImage: "star", description: Text("Right-click a nearby device to make it a favorite, or pair one.")).frame(maxWidth: .infinity)
            }
            ForEach(preferences.known) { device in
                LabeledContent {
                    Button("Edit…") { edited = device }
                    Button("Remove", systemImage: "minus.circle") { Engine.device(forgotten(device)) }.labelStyle(.iconOnly).buttonStyle(.borderless).help("Remove")
                } label: {
                    Label {
                        Text(device.name)
                        Text(details(device)).foregroundStyle(.secondary)
                    } icon: { Image(systemName: device.symbol).foregroundStyle(.tint) }
                }
            }
        }
        Section {
            LabeledContent {
                Button("Pair…") { model.openWindow(); model.dialogs.append(.pair(nil)) }
            } label: { Text("Pair a device"); Text("Scan a code on another Mac or PC with this version of LocalSend.") }
            @Bindable var preferences = preferences
            Toggle(isOn: $preferences.shared.shareClipboard) {
                Text("Share the clipboard with paired devices")
                Text("Text that you copy on one device can be pasted on the others. Turn it on for each device. Passwords from password managers are left out.")
            }.disabled(preferences.shared.compatibility)
        }
        .sheet(item: $edited) { device in DeviceEditor(device: device) { edited = nil } }
    }

    private func forgotten(_ device: KnownDevice) -> KnownDevice {
        var device = device
        (device.favorite, device.blocked, device.paired, device.nickname, device.icon, device.accept, device.folder) = (false, false, false, "", "", nil, nil)
        return device
    }

    private func details(_ device: KnownDevice) -> String {
        var parts = [String]()
        if device.blocked { parts.append(String(localized: "Blocked")) }
        if device.paired { parts.append(String(localized: "Paired")) } else if device.favorite { parts.append(String(localized: "Favorite")) }
        if device.name != device.alias { parts.append(device.alias) }
        if let host = device.address?.host { parts.append(host) }
        return parts.joined(separator: " · ")
    }
}
