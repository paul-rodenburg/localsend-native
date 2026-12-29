import Charts
import QuickLook
import SwiftUI

/// The running transfer, floating above the other pages.
struct TransferBar: View {
    @Environment(AppModel.self) private var model
    let transfer: Transfer
    let more: Int

    var body: some View {
        HStack(spacing: 12) {
            DeviceIcon(device: transfer.device, size: 36)
            VStack(alignment: .leading, spacing: 5) {
                HStack {
                    Text(transfer.title).fontWeight(.semibold).lineLimit(1)
                    Spacer()
                    Text(more > 0 ? String(localized: "\(more) more") : transfer.details).font(.callout.monospacedDigit()).foregroundStyle(.secondary).lineLimit(1)
                }
                TransferProgress(transfer: transfer)
            }
            Button("Cancel", systemImage: "xmark") { Engine.cancel(transfer.id) }.labelStyle(.iconOnly).buttonStyle(.borderless).help("Cancel")
        }
        .padding(.horizontal, 16).padding(.vertical, 11)
        .contentShape(.rect).onTapGesture { model.page = .transfer(transfer.id) }
        .glassEffect(.regular.interactive(), in: .rect(cornerRadius: 24))
        .frame(maxWidth: 720).padding(.horizontal, 20).padding(.bottom, 16)
    }
}

private struct TransferProgress: View {
    let transfer: Transfer
    var body: some View {
        Group {
            if transfer.state.ended || transfer.state == .active { ProgressView(value: transfer.fraction) } else { ProgressView() }
        }
        .progressViewStyle(.linear).tint(transfer.state == .active ? .accentColor : transfer.color).accessibilityLabel(transfer.title)
    }
}

struct TransferView: View {
    @Environment(AppModel.self) private var model
    let transfer: Transfer
    @State private var preview: URL?

    var body: some View {
        List {
            Section {
                VStack(spacing: 14) {
                    DeviceIcon(device: transfer.device, size: 72).overlay(alignment: .bottomTrailing) {
                        if transfer.state.ended {
                            Image(systemName: transfer.icon).font(.title2).symbolRenderingMode(.palette).foregroundStyle(.white, transfer.color)
                                .padding(2).background(.background, in: .circle).transition(.scale)
                        }
                    }
                    VStack(spacing: 4) {
                        Text(transfer.title).font(.title2.bold()).multilineTextAlignment(.center)
                        Text(transfer.details).foregroundStyle(.secondary).monospacedDigit().contentTransition(.numericText())
                        if let error = transfer.error { Text(error).foregroundStyle(.orange).multilineTextAlignment(.center).textSelection(.enabled) }
                    }
                    TransferProgress(transfer: transfer).frame(maxWidth: 420)
                    if transfer.samples.count > 3 { SpeedGraph(transfer: transfer).frame(maxWidth: 420) }
                    actions
                }
                .frame(maxWidth: .infinity).padding(.vertical, 18).listRowSeparator(.hidden)
                .animation(.smooth, value: transfer.state)
            }
            Section {
                let current = transfer.state == .active ? transfer.files.first { $0.state == nil }?.id : nil
                ForEach(transfer.files) { file in
                    FileRow(file: file, active: file.id == current)
                        .contentShape(.rect).onTapGesture(count: 2) { preview = file.path.map { URL(filePath: $0) } }
                        .contextMenu {
                            if let url = file.path.map({ URL(filePath: $0) }) {
                                Button("Open", systemImage: "arrow.up.forward.app") { NSWorkspace.shared.open(url) }
                                Button("Quick Look", systemImage: "eye") { preview = url }
                                Button("Show in Finder", systemImage: "folder") { NSWorkspace.shared.activateFileViewerSelecting([url]) }
                            }
                        }
                }
            } header: {
                if !transfer.files.isEmpty { Text(transfer.state.ended ? String(localized: "Files") : String(localized: "\(transfer.finishedFiles) of \(transfer.files.count) files")) }
            }
        }
        .listStyle(.inset).quickLookPreview($preview, in: transfer.savedURLs)
        .navigationTitle(transfer.device.name).navigationSubtitle(transfer.incoming ? "Incoming" : "Outgoing")
    }

    private var actions: some View {
        HStack(spacing: 10) {
            if !transfer.state.ended {
                Button("Cancel", role: .cancel) { Engine.cancel(transfer.id) }.buttonStyle(.glass)
            } else {
                if !transfer.savedURLs.isEmpty {
                    Button("Show in Finder", systemImage: "folder") { NSWorkspace.shared.activateFileViewerSelecting(transfer.savedURLs) }.buttonStyle(.glassProminent)
                    Button("Preview", systemImage: "eye") { preview = transfer.savedURLs[0] }.buttonStyle(.glass)
                    if transfer.savedURLs.count == 1 { Button("Open") { NSWorkspace.shared.open(transfer.savedURLs[0]) }.buttonStyle(.glass) }
                }
                if !transfer.incoming, transfer.state != .finished, !transfer.items.isEmpty {
                    Button("Try Again", systemImage: "arrow.clockwise") { model.sendAgain(transfer) }.buttonStyle(.glassProminent)
                }
                Button("Done") {
                    if !transfer.incoming, transfer.state == .finished { model.selection = [] }
                    model.remove(transfer)
                }.buttonStyle(.glass)
            }
        }.controlSize(.large)
    }
}

/// The speed since the start of the transfer.
private struct SpeedGraph: View {
    let transfer: Transfer

    var body: some View {
        let highest = transfer.samples.map(\.speed).max() ?? 0
        VStack(alignment: .leading, spacing: 4) {
            Chart(transfer.samples) { sample in
                AreaMark(x: .value("Time", sample.time), y: .value("Speed", sample.speed)).foregroundStyle(.tint.opacity(0.18))
                LineMark(x: .value("Time", sample.time), y: .value("Speed", sample.speed)).foregroundStyle(.tint)
            }
            .chartXAxis(.hidden).chartYAxis(.hidden).chartXScale(domain: .automatic(includesZero: false)).frame(height: 56)
            Text("Highest speed \(bytes(highest))/s").font(.caption).foregroundStyle(.secondary).monospacedDigit()
        }
        .accessibilityElement(children: .ignore).accessibilityLabel("Highest speed \(bytes(highest))/s")
    }
}

private struct FileRow: View {
    let file: Transfer.File
    let active: Bool

    var body: some View {
        HStack(spacing: 12) {
            FileIcon(url: file.path.map { URL(filePath: $0) }, name: file.name, size: 28)
            VStack(alignment: .leading, spacing: 1) {
                Text(file.name).lineLimit(1).truncationMode(.middle)
                if let error = file.error { Text(error).font(.caption).foregroundStyle(.orange).lineLimit(2) }
            }
            Spacer(minLength: 8)
            Text(bytes(file.size)).foregroundStyle(.secondary).monospacedDigit()
            Group {
                switch file.state {
                case .finished: Image(systemName: "checkmark.circle.fill").foregroundStyle(.green).accessibilityLabel("Finished")
                case .failed: Image(systemName: "exclamationmark.triangle.fill").foregroundStyle(.orange).accessibilityLabel("Failed")
                case nil: if active { ProgressView().controlSize(.small) }
                }
            }.frame(width: 20)
        }.padding(.vertical, 3)
    }
}
