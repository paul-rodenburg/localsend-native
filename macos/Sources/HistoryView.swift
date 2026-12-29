import QuickLook
import SwiftUI

struct HistoryView: View {
    @Environment(AppModel.self) private var model
    @State private var selection = Set<HistoryEntry.ID>()
    @State private var order = [KeyPathComparator(\HistoryEntry.date, order: .reverse)]
    @State private var query = ""
    @State private var preview: URL?
    @State private var clearing = false
    @State private var shown = Shown.all

    private enum Shown: Hashable { case all, received, sent }

    private var entries: [HistoryEntry] {
        model.history.filter {
            (shown == .all || $0.incoming == (shown == .received)) &&
                (query.isEmpty || $0.name.localizedCaseInsensitiveContains(query) || $0.device.localizedCaseInsensitiveContains(query))
        }.sorted(using: order)
    }

    var body: some View {
        table.searchable(text: $query, prompt: "Name or device")
        .overlay { placeholder }
        .navigationTitle("History").navigationSubtitle("")
        .toolbar {
            ToolbarItem {
                Picker("Show", selection: $shown) {
                    Text("All").tag(Shown.all)
                    Text("Received").tag(Shown.received)
                    Text("Sent").tag(Shown.sent)
                }.pickerStyle(.segmented)
            }
            ToolbarItem {
                Button("Quick Look", systemImage: "eye") { preview = previewable }
                    .disabled(previewable == nil).help("Preview the selected file")
            }
            ToolbarItem {
                Button("Clear History", systemImage: "trash") { clearing = true }.disabled(model.history.isEmpty).help("Clear history")
            }
        }
        .confirmationDialog("Clear the history?", isPresented: $clearing) {
            Button("Clear History", role: .destructive) { Engine.clearHistory() }
        } message: { Text("The files stay where they are.") }
    }

    private var table: some View {
        let entries = entries
        return Table(entries, selection: $selection, sortOrder: $order) {
            TableColumn("Name", value: \.name) { NameCell(entry: $0) }.width(min: 180, ideal: 320)
            TableColumn("Device", value: \.device) { DeviceCell(entry: $0) }.width(min: 90, ideal: 160)
            TableColumn("Size", value: \.size) { Detail(text: bytes($0.size)) }.width(min: 60, ideal: 80)
            TableColumn("Date", value: \.date) { Detail(text: $0.time.formatted(.dateTime.day().month().year().hour().minute())) }.width(min: 120, ideal: 160)
        }
        .contextMenu(forSelectionType: HistoryEntry.ID.self) { ids in
            EntryMenu(chosen: chosen(ids)) { preview = $0 }
        } primaryAction: { ids in
            for entry in chosen(ids) where entry.exists {
                if let url = entry.url { NSWorkspace.shared.open(url) } else { copyToPasteboard(entry.name); model.show(String(localized: "Message copied.")) }
            }
        }
        .onKeyPress(.space) {
            guard let url = previewable else { return .ignored }
            preview = url
            return .handled
        }
        .onDeleteCommand { Engine.removeHistory(selection) }
        .quickLookPreview($preview, in: entries.filter(\.exists).compactMap(\.url))
    }

    @ViewBuilder private var placeholder: some View {
        if entries.isEmpty {
            if query.isEmpty { ContentUnavailableView("Nothing here yet", systemImage: "clock", description: Text("Files and messages that you send and receive appear here.")) }
            else { ContentUnavailableView.search(text: query) }
        }
    }

    private var previewable: URL? { chosen(selection).filter(\.exists).compactMap(\.url).first }
    private func chosen(_ ids: Set<HistoryEntry.ID>) -> [HistoryEntry] { entries.filter { ids.contains($0.id) } }
}

private struct EntryMenu: View {
    @Environment(AppModel.self) private var model
    let chosen: [HistoryEntry]
    let preview: (URL) -> Void

    var body: some View {
        let urls = chosen.filter(\.exists).compactMap(\.url)
        if let first = urls.first {
            Button("Open", systemImage: "arrow.up.forward.app") { urls.forEach { NSWorkspace.shared.open($0) } }
            Button("Quick Look", systemImage: "eye") { preview(first) }
            Button("Show in Finder", systemImage: "folder") { NSWorkspace.shared.activateFileViewerSelecting(urls) }
            Divider()
        }
        if !chosen.isEmpty {
            Menu("Send Again", systemImage: "paperplane") {
                if let same { Button(same.name, systemImage: same.symbol) { model.sendAgain(chosen, to: same) }; Divider() }
                ForEach(model.devices.filter { $0 != same }) { device in Button(device.name, systemImage: device.symbol) { model.sendAgain(chosen, to: device) } }
                Divider()
                Button("Choose Later…") { model.sendAgain(chosen, to: nil) }
            }
            Button("Copy", systemImage: "document.on.document") { copyToPasteboard(chosen.map { $0.path ?? $0.name }.joined(separator: "\n")) }
            // Only the entry goes away, never the file.
            Button("Remove from History", systemImage: "trash") { Engine.removeHistory(Set(chosen.map(\.id))) }
        }
    }

    /// The device of the entries, when they have the same one.
    private var same: Device? { Set(chosen.map(\.fingerprint)).count == 1 ? model.device(chosen[0].fingerprint) : nil }
}

private struct Detail: View {
    let text: String
    var body: some View { Text(text).foregroundStyle(.secondary).monospacedDigit().lineLimit(1) }
}

private struct NameCell: View {
    let entry: HistoryEntry

    var body: some View {
        // The sandbox does not tell whether a sent file is gone or only out of reach.
        let missing = entry.incoming && !entry.exists
        HStack(spacing: 8) {
            if entry.path == nil { Image(systemName: "text.bubble").foregroundStyle(.tint).frame(width: 20) }
            else { FileIcon(url: entry.exists ? entry.url : nil, name: entry.name, size: 20) }
            Text(entry.name).lineLimit(1).truncationMode(.middle).foregroundStyle(missing ? .secondary : .primary)
        }.help(missing ? String(localized: "\(entry.name) was moved or deleted") : entry.name)
    }
}

private struct DeviceCell: View {
    let entry: HistoryEntry

    var body: some View {
        Label(entry.device, systemImage: entry.incoming ? "arrow.down.circle" : "arrow.up.circle").lineLimit(1)
            .help(entry.incoming ? "Received from \(entry.device)" : "Sent to \(entry.device)")
    }
}

private extension HistoryEntry {
    var exists: Bool { path.map(FileManager.default.fileExists) ?? true }
}
