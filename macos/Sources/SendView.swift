import SwiftUI

struct SendView: View {
    @Environment(AppModel.self) private var model
    @State private var dropping = false

    var body: some View {
        ScrollView {
            VStack(alignment: .leading, spacing: 26) {
                if model.selection.isEmpty { DropZone(dropping: dropping) } else { selection }
                devices
            }
            .padding(20).frame(maxWidth: 860).frame(maxWidth: .infinity)
        }
        .dropDestination(for: DroppedItem.self) { items, _ in
            model.add(items)
            return !items.isEmpty
        } isTargeted: { dropping = $0 }
        .animation(.smooth, value: model.selection)
        .animation(.smooth, value: model.devices)
        .navigationTitle("Send")
        .navigationSubtitle(model.selection.isEmpty ? "" : "\(itemCount) · \(size)")
        .toolbar {
            ToolbarItemGroup {
                Button("Add Files", systemImage: "plus") { model.chooseFiles() }.help("Add files or folders")
                Button("New Message", systemImage: "text.bubble") { model.dialogs.append(.compose(nil)) }.help("Write a message")
                Button("Paste", systemImage: "document.on.clipboard") { model.paste() }.help("Add the contents of the clipboard")
            }
            ToolbarSpacer(.fixed)
            ToolbarItem {
                Button("Search", systemImage: "arrow.clockwise") { Engine.refresh(scan: true) }
                    .symbolEffect(.rotate, options: .repeat(.continuous), isActive: model.searching).help("Search for devices")
            }
        }
    }

    private var size: String { bytes(model.selection.reduce(0) { $0 + ($1.size ?? 0) }) }
    private var itemCount: String { model.selection.count == 1 ? String(localized: "1 item") : String(localized: "\(model.selection.count) items") }

    private var selection: some View {
        VStack(alignment: .leading, spacing: 10) {
            HStack {
                Text("Ready to send").font(.title3.bold())
                Spacer()
                Button("Clear") { model.selection = [] }.buttonStyle(.plain).foregroundStyle(.tint)
            }
            VStack(spacing: 0) {
                ForEach(model.selection) { item in
                    if item != model.selection.first { Divider().padding(.leading, 56) }
                    ItemRow(item: item) { model.selection.removeAll { $0.id == item.id } }
                }
            }
            .background(dropping ? AnyShapeStyle(.tint.opacity(0.15)) : AnyShapeStyle(.quinary), in: .rect(cornerRadius: 16))
        }
    }

    private var devices: some View {
        VStack(alignment: .leading, spacing: 10) {
            HStack(spacing: 8) {
                Text("Devices").font(.title3.bold())
                if model.searching { ProgressView().controlSize(.small) }
                Spacer()
                if model.targets == nil {
                    if model.devices.count > 1 { Button("Choose Several") { model.targets = [] }.buttonStyle(.plain).foregroundStyle(.tint).help("Send to several devices at once") }
                    Menu("Add Device") {
                        Button("Connect to Address…", systemImage: "network") { model.dialogs.append(.address) }
                        Button("Pair a Device…", systemImage: "qrcode") { model.dialogs.append(.pair(nil)) }
                    }.menuStyle(.borderlessButton).fixedSize()
                } else { Button("Cancel") { model.targets = nil }.buttonStyle(.plain).foregroundStyle(.tint) }
            }
            if model.devices.isEmpty {
                ContentUnavailableView {
                    Label(model.searching ? "Looking for devices…" : "No devices found", systemImage: "dot.radiowaves.left.and.right")
                        .symbolEffect(.variableColor.iterative, isActive: model.searching)
                } description: {
                    Text("Open LocalSend on the other device and connect both to the same network. A VPN or a guest network can keep them apart.")
                } actions: {
                    Button("Check the Connection…") { model.dialogs.append(.check) }
                }
                .frame(maxWidth: .infinity).padding(.vertical, 20).background(.quinary, in: .rect(cornerRadius: 16))
            } else {
                LazyVGrid(columns: [GridItem(.adaptive(minimum: 230), spacing: 12)], spacing: 12) {
                    ForEach(model.devices) { DeviceCard(device: $0) }
                }
                if let targets = model.targets { sendToTargets(targets.count) }
                else { Text(hint).font(.callout).foregroundStyle(.secondary) }
            }
        }
    }

    private var hint: String {
        if model.devices.allSatisfy({ !$0.online }) { return String(localized: "Your favorites are not nearby. You can already send, and the files follow as soon as they are.") }
        return model.selection.isEmpty ? String(localized: "Click a device to choose files, or drop them on it.") : String(localized: "Click a device to send.")
    }

    private func sendToTargets(_ count: Int) -> some View {
        HStack {
            Text(model.selection.isEmpty ? "Add files, then choose the devices." : "Choose the devices that get the files.").font(.callout).foregroundStyle(.secondary)
            Spacer()
            Button(count == 1 ? String(localized: "Send to 1 Device") : String(localized: "Send to \(count) Devices"), systemImage: "paperplane.fill") { model.sendToTargets() }
                .buttonStyle(.glassProminent).controlSize(.large).disabled(count == 0 || model.selection.isEmpty)
        }
    }
}

private struct DropZone: View {
    @Environment(AppModel.self) private var model
    let dropping: Bool

    var body: some View {
        VStack(spacing: 14) {
            Image(systemName: "square.and.arrow.up.on.square").font(.system(size: 44, weight: .medium))
                .symbolRenderingMode(.hierarchical).foregroundStyle(.tint).symbolEffect(.bounce, value: dropping).accessibilityHidden(true)
            VStack(spacing: 4) {
                Text(dropping ? "Release to add" : "Drop files here").font(.title2.bold())
                Text("Files, folders, links and text go straight to the other device.").foregroundStyle(.secondary)
            }.multilineTextAlignment(.center)
            HStack(spacing: 10) {
                Button("Choose Files…", systemImage: "folder") { model.chooseFiles() }.buttonStyle(.glassProminent)
                Button("Write Message…", systemImage: "text.bubble") { model.dialogs.append(.compose(nil)) }.buttonStyle(.glass)
            }.controlSize(.large)
        }
        .padding(.vertical, 34).padding(.horizontal, 20).frame(maxWidth: .infinity)
        .background(.tint.opacity(dropping ? 0.16 : 0.05), in: .rect(cornerRadius: 22))
        .overlay {
            RoundedRectangle(cornerRadius: 22).strokeBorder(.tint.opacity(dropping ? 1 : 0.4), style: StrokeStyle(lineWidth: 1.5, dash: [7, 5]))
        }
    }
}

private struct ItemRow: View {
    let item: SendItem
    let remove: () -> Void

    var body: some View {
        HStack(spacing: 12) {
            switch item.content {
            case let .file(url): FileIcon(url: url)
            case .text: Image(systemName: "text.bubble").font(.title2).foregroundStyle(.tint).frame(width: 32, height: 32)
            }
            Text(item.name).lineLimit(1).truncationMode(.middle)
            Spacer(minLength: 8)
            if let size = item.size { Text(bytes(size)).foregroundStyle(.secondary).monospacedDigit() }
            else { ProgressView().controlSize(.small) }
            Button("Remove", systemImage: "xmark.circle.fill", action: remove).labelStyle(.iconOnly).buttonStyle(.borderless)
                .foregroundStyle(.tertiary).accessibilityLabel("Remove \(item.name)")
        }
        .padding(.horizontal, 12).padding(.vertical, 8)
    }
}

private struct DeviceCard: View {
    @Environment(AppModel.self) private var model
    @Environment(Preferences.self) private var preferences
    let device: Device
    @State private var hovering = false
    @State private var dropping = false

    var body: some View {
        Button { model.pick(device) } label: {
            HStack(spacing: 12) {
                DeviceIcon(device: device)
                VStack(alignment: .leading, spacing: 2) {
                    HStack(spacing: 5) {
                        Text(device.name).font(.headline).lineLimit(1)
                        if device.favorite { Image(systemName: "star.fill").font(.caption).foregroundStyle(.yellow).accessibilityLabel("Favorite") }
                        if device.paired { Image(systemName: "link").font(.caption).foregroundStyle(.tint).accessibilityLabel("Paired") }
                    }
                    Text(device.details).font(.callout).foregroundStyle(.secondary).lineLimit(1).truncationMode(.middle)
                }
                Spacer(minLength: 0)
                if let targets = model.targets {
                    let chosen = targets.contains(device.id)
                    Image(systemName: chosen ? "checkmark.circle.fill" : "circle").font(.title2).foregroundStyle(chosen ? AnyShapeStyle(.tint) : AnyShapeStyle(.tertiary))
                        .accessibilityLabel(chosen ? "Chosen" : "Not chosen")
                }
            }
            .opacity(device.online ? 1 : 0.6)
            .padding(12).contentShape(.rect(cornerRadius: 16))
            .background(dropping ? AnyShapeStyle(.tint.opacity(0.2)) : hovering ? AnyShapeStyle(.quaternary) : AnyShapeStyle(.quinary), in: .rect(cornerRadius: 16))
            .overlay { if dropping { RoundedRectangle(cornerRadius: 16).strokeBorder(.tint, lineWidth: 2) } }
        }
        .buttonStyle(.plain).onHover { hovering = $0 }
        .help(device.online ? "Send to \(device.name)" : "Files are sent when \(device.name) comes nearby.")
        .dropDestination(for: DroppedItem.self) { items, _ in
            let dropped = items.map { item in
                switch item {
                case let .url(url): SendItem(content: url.isFileURL ? .file(url) : .text(url.absoluteString))
                case let .text(text): SendItem(content: .text(text))
                }
            }
            model.send(dropped, to: [device])
            return !dropped.isEmpty
        } isTargeted: { dropping = $0 }
        .contextMenu {
            Button("Send Files…", systemImage: "folder") { model.chooseFiles(for: device) }
            Button("Send Message…", systemImage: "text.bubble") { model.dialogs.append(.compose(device)) }
            Divider()
            Button(device.favorite ? "Remove from Favorites" : "Add to Favorites", systemImage: "star") { preferences.toggleFavorite(device) }
            Button("Edit Device…", systemImage: "slider.horizontal.3") { model.dialogs.append(.device(preferences.known(device.id) ?? KnownDevice(device))) }
            if let host = device.address?.host { Button("Copy Address", systemImage: "document.on.document") { copyToPasteboard(host) } }
            Divider()
            Button("Block", systemImage: "hand.raised", role: .destructive) { preferences.change(device) { $0.blocked = true } }
        }
    }
}
