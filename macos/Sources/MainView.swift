import SwiftUI

struct MainView: View {
    @Environment(AppModel.self) private var model
    @Environment(Preferences.self) private var preferences

    var body: some View {
        NavigationSplitView {
            Sidebar().navigationSplitViewColumnWidth(min: 200, ideal: 230, max: 320)
        } detail: {
            detail.frame(maxWidth: .infinity, maxHeight: .infinity)
                .safeAreaInset(edge: .top, spacing: 0) { banners }
                .safeAreaBar(edge: .bottom) {
                    if let transfer = model.active.first, model.page != .transfer(transfer.id) {
                        TransferBar(transfer: transfer, more: model.active.count - 1).transition(.move(edge: .bottom).combined(with: .opacity))
                    }
                }
                .animation(.smooth, value: model.active.map(\.id))
        }
        .frame(minWidth: 720, minHeight: 480)
        .sheet(item: Binding(get: { model.dialogs.first }, set: { if $0 == nil { model.dismissDialog() } })) { DialogView(dialog: $0) }
    }

    @ViewBuilder private var detail: some View {
        switch model.page {
        case .send: SendView()
        case .receive: ReceiveView()
        case .link: LinkView()
        case .history: HistoryView()
        case .statistics: StatisticsView()
        case let .transfer(id):
            if let transfer = model.transfer(id) { TransferView(transfer: transfer).id(id) }
        }
    }

    @ViewBuilder private var banners: some View {
        VStack(spacing: 8) {
            if let status = model.status, let error = status.error {
                Banner(icon: "exclamationmark.triangle.fill", color: .orange,
                       text: status.portInUse ? String(localized: "Port \(String(status.port)) is used by another app, often another copy of LocalSend. Nearby devices cannot reach this Mac.") : error) {
                    if status.portInUse { Button("Use Port \(String(status.port + 1))") { model.useNextPort() } }
                    Button("Try Again") { Engine.restart() }
                }
            }
            if let notice = model.notice {
                Banner(icon: "info.circle.fill", color: .accentColor, text: notice.text) {
                    Button("Close", systemImage: "xmark") { model.notice = nil }.labelStyle(.iconOnly).buttonStyle(.borderless)
                }
            }
        }
        .padding(.horizontal, 20).padding(.top, model.status?.error == nil && model.notice == nil ? 0 : 8)
        .animation(.smooth, value: model.notice)
    }
}

private struct Banner<Actions: View>: View {
    let icon: String
    let color: Color
    let text: String
    @ViewBuilder let actions: Actions

    var body: some View {
        HStack(spacing: 10) {
            Image(systemName: icon).foregroundStyle(color).accessibilityHidden(true)
            Text(text).lineLimit(3).fixedSize(horizontal: false, vertical: true).textSelection(.enabled)
            Spacer(minLength: 8)
            actions
        }
        .padding(.horizontal, 14).padding(.vertical, 10)
        .background(color.opacity(0.12), in: .rect(cornerRadius: 12))
    }
}

private struct Sidebar: View {
    @Environment(AppModel.self) private var model
    @Environment(Preferences.self) private var preferences

    var body: some View {
        List(selection: Binding<Page?>(get: { model.page }, set: { if let page = $0 { model.page = page } })) {
            Label("Send", systemImage: "paperplane").badge(model.selection.count).tag(Page.send)
            Label("Receive", systemImage: "tray.and.arrow.down").tag(Page.receive)
            Label("Browser Link", systemImage: "link").badge(model.status?.link == nil ? nil : Text("On")).tag(Page.link)
            Label("History", systemImage: "clock").tag(Page.history)
            Label("Statistics", systemImage: "chart.bar").tag(Page.statistics)
            if !model.transfers.isEmpty {
                Section("Transfers") {
                    ForEach(model.transfers) { transfer in
                        TransferRow(transfer: transfer).tag(Page.transfer(transfer.id))
                            .contextMenu {
                                if transfer.state.ended { Button("Remove", systemImage: "xmark") { model.remove(transfer) } }
                                else { Button("Cancel", systemImage: "xmark") { Engine.cancel(transfer.id) } }
                            }
                    }
                }
            }
        }
        .safeAreaBar(edge: .bottom) {
            VStack(spacing: 0) {
                if model.updates.found { updateReady }
                identity
            }
        }
    }

    private var updateReady: some View {
        Button {
            model.openSettings(.updates)
        } label: {
            Label(model.updates.restarts ? "Update Ready" : "Update Available", systemImage: "arrow.down.circle.fill").frame(maxWidth: .infinity)
        }.buttonStyle(.glass).padding(.horizontal, 12).help("Open the update settings")
    }

    private func presence(_ online: Bool) -> String {
        guard model.status != nil else { return String(localized: "Starting…") }
        guard online else { return String(localized: "Not reachable") }
        return switch model.visibility {
        case .everyone: String(localized: "Visible nearby")
        case .favorites: String(localized: "Visible to favorites")
        case .hidden: String(localized: "Hidden")
        }
    }

    private var identity: some View {
        let online = model.status != nil && model.status?.error == nil
        return Button { model.openSettings() } label: {
            HStack(spacing: 10) {
                Image(nsImage: NSImage(named: NSImage.computerName) ?? NSImage()).resizable().scaledToFit().frame(width: 30, height: 30).accessibilityHidden(true)
                VStack(alignment: .leading, spacing: 1) {
                    Text(preferences.displayName).fontWeight(.medium).lineLimit(1)
                    HStack(spacing: 5) {
                        Circle().fill(!online ? .orange : model.visibility == .hidden ? .gray : .green).frame(width: 7, height: 7)
                        Text(presence(online)).font(.caption).foregroundStyle(.secondary)
                    }
                }
                Spacer(minLength: 0)
                Image(systemName: "gearshape").foregroundStyle(.secondary)
            }.contentShape(.rect)
        }
        .buttonStyle(.plain).padding(.horizontal, 16).padding(.vertical, 12).help("Settings")
        .accessibilityLabel("Settings for \(preferences.displayName)")
    }
}

private struct TransferRow: View {
    let transfer: Transfer
    @Environment(\.backgroundProminence) private var prominence

    var body: some View {
        Label {
            Text(transfer.device.name).lineLimit(1)
        } icon: {
            if transfer.state == .active {
                ProgressView(value: transfer.fraction).progressViewStyle(.circular).controlSize(.small)
            } else {
                Image(systemName: transfer.icon).foregroundStyle(prominence == .increased ? .white : transfer.color)
            }
        }
        .help(transfer.title).accessibilityValue(transfer.title)
    }
}
