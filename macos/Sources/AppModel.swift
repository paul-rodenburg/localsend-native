import AppKit
import Network
import Observation
import SwiftUI
import WidgetKit

/// Something to send: a file, a folder or a text.
nonisolated struct SendItem: Identifiable, Hashable {
    enum Content: Hashable { case file(URL), text(String) }
    let id = UUID()
    let content: Content
    var size: Int64?

    var name: String {
        switch content {
        case let .file(url): url.lastPathComponent
        case let .text(text): text.trimmingCharacters(in: .whitespacesAndNewlines).components(separatedBy: .newlines).first ?? ""
        }
    }

    var engineItem: EngineItem {
        switch content {
        case let .file(url): .path(url.path)
        case let .text(text): .text(text)
        }
    }
}

@Observable
final class Transfer: Identifiable {
    struct Sample: Identifiable {
        let id: Int
        /// Seconds since the start.
        let time: Double
        let speed: Int64
    }

    struct File: Identifiable {
        let id: String
        let name: String
        let size: Int64
        var state: FileResult.State?
        var path: String?
        var error: String?
    }

    let id: String
    let incoming: Bool
    var device: Device
    var files: [File] = []
    var total: Int64 = 0
    var bytes: Int64 = 0
    var state = TransferState.preparing
    var error: String?
    var speed: Int64 = 0
    /// The speeds so far, for the graph.
    var samples: [Sample] = []
    let start = Date.now
    /// Kept to send again.
    @ObservationIgnored var items: [SendItem] = []

    init(id: String, incoming: Bool, device: Device) {
        self.id = id
        self.incoming = incoming
        self.device = device
    }

    var fraction: Double { total > 0 ? min(1, Double(bytes) / Double(total)) : state == .finished ? 1 : 0 }
    var finishedFiles: Int { files.count { $0.state != nil } }
    var savedURLs: [URL] { files.compactMap { $0.path.map { URL(filePath: $0) } } }

    func update(bytes: Int64, speed: Int64) {
        self.bytes = bytes
        self.speed = speed
        let time = Date.now.timeIntervalSince(start)
        guard speed > 0, time - (samples.last?.time ?? 0) >= 0.5 else { return }
        samples.append(Sample(id: (samples.last?.id ?? 0) + 1, time: time, speed: speed))
        // A long transfer keeps every other point.
        if samples.count > 400 { samples = samples.enumerated().filter { $0.offset.isMultiple(of: 2) }.map(\.element) }
    }

    var title: String {
        let name = device.name
        return switch state {
        case .queued: String(localized: "Waiting for \(name) to come nearby")
        case .preparing: String(localized: "Preparing…")
        case .waiting: String(localized: "Waiting for \(name) to accept…")
        case .pin, .pinInvalid: String(localized: "PIN required")
        case .active: incoming ? String(localized: "Receiving from \(name)") : String(localized: "Sending to \(name)")
        case .interrupted: String(localized: "Connection lost. Continues when \(name) is back.")
        case .finished: incoming ? String(localized: "Received from \(name)") : String(localized: "Sent to \(name)")
        case .failed: files.contains { $0.state == .finished } ? String(localized: "Some files failed") : String(localized: "Transfer failed")
        case .declined: String(localized: "\(name) declined")
        case .busy: String(localized: "\(name) is busy with another transfer")
        case .cancelled: String(localized: "Cancelled")
        case .cancelledByPeer: String(localized: "Cancelled by \(name)")
        }
    }

    /// Progress, speed and the remaining time.
    var details: String {
        guard state == .active || state == .interrupted else { return "\(fileCount(max(files.count, items.count))) · \(LocalSend.bytes(total))" }
        var parts = [String(localized: "\(LocalSend.bytes(bytes)) of \(LocalSend.bytes(total))")]
        if speed > 0, state == .active {
            parts.append(String(localized: "\(LocalSend.bytes(speed))/s"))
            let left = Duration.seconds(Double(total - bytes) / Double(speed))
            parts.append(String(localized: "\(left.formatted(.units(allowed: [.hours, .minutes, .seconds], width: .narrow, maximumUnitCount: 2))) left"))
        }
        return parts.joined(separator: " · ")
    }

    var icon: String {
        switch state {
        case .finished: "checkmark.circle.fill"
        case .failed: "exclamationmark.triangle.fill"
        case .declined, .cancelled, .cancelledByPeer, .busy: "xmark.circle.fill"
        case .pin, .pinInvalid: "lock.fill"
        case .queued: "clock.fill"
        case .interrupted: "wifi.exclamationmark"
        default: incoming ? "arrow.down.circle.fill" : "arrow.up.circle.fill"
        }
    }

    var color: Color {
        switch state {
        case .finished: .green
        case .failed, .interrupted: .orange
        case .declined, .cancelled, .cancelledByPeer, .busy, .queued: .secondary
        default: .accentColor
        }
    }
}

nonisolated struct Notice: Identifiable, Equatable {
    let id = UUID()
    var text: String
}

nonisolated enum Page: Hashable {
    case send, receive, link, history, statistics
    case transfer(String)
}

/// The dialogs of the main window, shown one after another.
enum Dialog: Identifiable {
    case request(IncomingRequest)
    case message(IncomingRequest)
    case pin(Transfer)
    case compose(Device?)
    case address
    case pair(String?)
    case device(KnownDevice)
    case check

    var id: String {
        switch self {
        case let .request(request): "request" + request.id
        case let .message(request): "message" + request.id
        case let .pin(transfer): "pin" + transfer.id
        case .compose: "compose"
        case .address: "address"
        case .pair: "pair"
        case .device: "device"
        case .check: "check"
        }
    }
}

@Observable
final class AppModel {
    static let shared = AppModel()

    let preferences = Preferences()
    var page = Page.send
    var status: Status?
    var devices: [Device] = []
    var searching = false
    var selection: [SendItem] = []
    /// The devices chosen to send to together. `nil` sends with one click.
    var targets: Set<String>?
    var transfers: [Transfer] = []
    var history: [HistoryEntry] = []
    var statistics = Statistics()
    var dialogs: [Dialog] = []
    var downloadRequests: [DownloadRequest] = []
    var downloads: [String] = []
    var notice: Notice?
    var probing = false
    /// The address that the last search in the dialog did not reach.
    var unanswered: String?
    /// Who can see this Mac on the current network.
    var visibility = Visibility.everyone
    var network: NetworkName?
    var pairingCode: String?
    var pairingError: String?
    var findings: [Finding]?
    var settingsPage = SettingsPage.general
    let updates = Updates()

    @ObservationIgnored var showWindow: (String) -> Void = { _ in }
    @ObservationIgnored private let monitor = NWPathMonitor()
    @ObservationIgnored private var path: [String]?
    @ObservationIgnored private var platform: Platform?
    @ObservationIgnored private var activity: (any NSObjectProtocol)?
    @ObservationIgnored private var favorites: [SharedDevice]?
    @ObservationIgnored private let clipboard = ClipboardMonitor()

    func openWindow() { showWindow("main") }

    func openSettings(_ page: SettingsPage? = nil) {
        if let page { settingsPage = page }
        showWindow("settings")
        NSApp.activate()
    }

    func start() {
        preferences.applyAppearance()
        FileAccess.restore()
        Engine.start()
        reportPlatform()
        // The engine binds one socket per network interface.
        monitor.pathUpdateHandler = { path in
            let interfaces = path.availableInterfaces.map(\.name) + path.gateways.map { "\($0)" }
            let network = CurrentNetwork.identify(path)
            Task { @MainActor in AppModel.shared.networkChanged(interfaces, network) }
        }
        monitor.start(queue: .global())
        NSWorkspace.shared.notificationCenter.addObserver(forName: NSWorkspace.didWakeNotification, object: nil, queue: .main) { _ in
            MainActor.assumeIsolated { Engine.restart() }
        }
        NotificationCenter.default.addObserver(forName: NSApplication.didBecomeActiveNotification, object: nil, queue: .main) { _ in
            MainActor.assumeIsolated { AppModel.shared.reportPlatform() }
        }
        // Devices that left stay visible until the next search. Without a window, the widgets and the queue need it less often.
        Task {
            while true {
                try? await Task.sleep(for: .seconds(NSApp.windows.contains { $0.isVisible && $0.canBecomeMain } ? 30 : 60))
                Engine.refresh(scan: false)
            }
        }
    }

    /// Tells the engine about this Mac, and later when something changed.
    private func reportPlatform() {
        _ = preferences.refreshComputerName()
        let current = Platform(computerName: preferences.computerName, dataFolder: URL.applicationSupportDirectory.appending(path: "LocalSend").path,
                               downloads: Preferences.downloads.path, language: Bundle.main.preferredLocalizations.first ?? "en",
                               utcOffset: TimeZone.current.secondsFromGMT() / 60)
        guard current != platform else { return }
        platform = current
        Engine.start(current)
    }

    private func networkChanged(_ interfaces: [String], _ network: NetworkName?) {
        defer { path = interfaces }
        Engine.network(network)
        if path != nil, path != interfaces { Engine.restart() }
    }

    func useNextPort() { preferences.shared.port = preferences.shared.port < 65535 ? preferences.shared.port + 1 : SharedSettings.defaultPort }

    // MARK: Engine

    func handle(_ event: EngineEvent) {
        switch event {
        case let .settings(settings):
            preferences.receive(settings)
            clipboard.active = settings.shareClipboard
        case let .knownDevices(devices): preferences.receive(devices)
        case let .history(entries): history = entries
        case let .statistics(statistics): self.statistics = statistics
        case let .visibility(visibility, network): (self.visibility, self.network) = (visibility, network)
        case let .status(status):
            self.status = status
            if status.link != .share { downloadRequests = []; downloads = [] }
        case let .devices(devices):
            self.devices = devices
            targets?.formIntersection(devices.map(\.id))
            shareFavorites()
        case let .searching(active): searching = active
        case let .probed(host, found):
            // The dialog can be closed before the answer, and then it is no longer of interest.
            guard probing else { return }
            probing = false
            guard found else { unanswered = host; return }
            page = .send
            dialogs.removeAll { $0.id == Dialog.address.id }
        case let .request(request):
            present(request.message == nil ? .request(request) : .message(request))
            if request.message == nil { Notifications.request(request) } else { Notifications.message(request) }
        case let .requestEnded(id):
            dialogs.removeAll { $0.id == "request" + id }
            Notifications.remove(id)
        case let .downloadRequest(request): downloadRequests.append(request)
        case let .downloading(host, name): downloads.insert("\(name) → \(host)", at: 0)
        case let .transfer(id, incoming, device, files):
            let transfer = transfer(id) ?? add(Transfer(id: id, incoming: incoming, device: device))
            transfer.device = device
            transfer.files = files.map { Transfer.File(id: $0.id, name: $0.name, size: $0.size) }
            transfer.total = files.reduce(0) { $0 + $1.size }
            if incoming, dialogs.isEmpty { page = .transfer(id) }
        case let .state(id, state, error): update(id, state, error)
        case let .progress(id, bytes, speed):
            transfer(id)?.update(bytes: bytes, speed: speed)
            DockProgress.show(progress)
        case let .fileState(result): finish(result)
        case let .convert(id, path): Task { Engine.converted(id, path: await convertToJPEG(path)) }
        case let .pairing(code): pairingCode = code
        case let .paired(device, error):
            pairingError = error
            guard let device else { return }
            dialogs.removeAll { $0.id == Dialog.pair(nil).id }
            show(String(localized: "Paired with \(device.name)."))
        case let .clipboard(device, text): clipboard.receive(text, from: device)
        case let .backedUp(error): show(error ?? String(localized: "The backup was saved."))
        case let .restored(app, error):
            if let error { return show(error) }
            if let app { preferences.app = app }
            let missing = Set(preferences.shared.folders + preferences.known.compactMap(\.folder)).filter { !FileAccess.writable($0) }
            show(missing.isEmpty ? String(localized: "The settings were restored.")
                 : String(localized: "The settings were restored. Choose these folders again, because macOS protects them: \(missing.sorted().map(abbreviated).joined(separator: ", "))"))
        case let .checked(findings): self.findings = findings
        case let .notice(text): show(text)
        }
    }

    /// The widgets run in another process, which cannot ask the engine.
    private func shareFavorites() {
        let current = devices.filter { $0.favorite || $0.paired }.map { SharedDevice(id: $0.id, name: $0.name, symbol: $0.symbol, online: $0.online) }
        guard current != favorites else { return }
        favorites = current
        SharedDevice.save(current)
        WidgetCenter.shared.reloadAllTimelines()
    }

    func transfer(_ id: String) -> Transfer? { transfers.first { $0.id == id } }
    /// Without the ones that wait for their device, which survive a restart.
    var active: [Transfer] { transfers.filter { !$0.state.ended && $0.state != .queued } }

    private var progress: Double? {
        let active = transfers.filter { $0.state == .active }
        let total = active.reduce(0) { $0 + $1.total }
        return total > 0 ? Double(active.reduce(0) { $0 + $1.bytes }) / Double(total) : nil
    }

    private func add(_ transfer: Transfer) -> Transfer {
        transfers.insert(transfer, at: 0)
        return transfer
    }

    private func update(_ id: String, _ state: TransferState, _ error: String?) {
        guard let transfer = transfer(id) else { return }
        transfer.state = state
        transfer.error = error
        dialogs.removeAll { $0.id == "pin" + id }
        let files = transfer.items.compactMap { if case let .file(url) = $0.content { url } else { nil } }
        if state == .queued, !files.isEmpty { FileAccess.keep(queued: id, files) }
        if state == .pin || state == .pinInvalid { dialogs.append(.pin(transfer)); openWindow() }
        if state.ended {
            DockProgress.show(progress)
            Notifications.ended(transfer)
            if !transfer.incoming { FileAccess.forget(queued: id) }
            if state == .finished, !files.isEmpty { FileAccess.keep(sent: files) }
            // What failed stays chosen, so that it can be sent again.
            if state == .finished { selection.removeAll { item in transfer.items.contains { $0.id == item.id } } }
        }
        // Keeps the Mac awake while files are on their way.
        if active.isEmpty {
            if let activity { ProcessInfo.processInfo.endActivity(activity) }
            activity = nil
        } else if activity == nil {
            activity = ProcessInfo.processInfo.beginActivity(options: [.userInitiated, .idleSystemSleepDisabled], reason: "Transferring files")
        }
    }

    private func finish(_ result: FileResult) {
        guard let transfer = transfer(result.id), let index = transfer.files.firstIndex(where: { $0.id == result.file }) else { return }
        transfer.files[index].state = result.state
        transfer.files[index].path = result.path
        transfer.files[index].error = result.error
        guard transfer.incoming, result.state == .finished, let path = result.path else { return }
        let url = URL(filePath: path)
        if preferences.app.finderTags { try? (url as NSURL).setResourceValue([transfer.device.name], forKey: .tagNamesKey) }
        if preferences.app.importPhotos { Task { if let problem = await PhotoImport.add(url) { show(problem) } } }
    }

    func show(_ text: String) {
        let notice = Notice(text: text)
        self.notice = notice
        Task {
            try? await Task.sleep(for: .seconds(6))
            if self.notice == notice { self.notice = nil }
        }
    }

    // MARK: Receiving

    private func present(_ dialog: Dialog) {
        dialogs.append(dialog)
        // Shows the window without taking the keyboard from another app.
        openWindow()
        if !NSApp.isActive { NSApp.requestUserAttention(.informationalRequest) }
    }

    func answer(_ request: IncomingRequest, files: [String]?) {
        dialogs.removeAll { $0.id == "request" + request.id }
        Notifications.remove(request.id)
        Engine.answer(request.id, files: files)
    }

    /// Answers from a notification.
    func answer(_ id: String, accept: Bool) {
        for case let .request(request) in dialogs where request.id == id {
            answer(request, files: accept ? request.files.map(\.id) : nil)
        }
    }

    /// Dismisses the front dialog. Leaving a question means no.
    func dismissDialog() {
        guard let dialog = dialogs.first else { return }
        switch dialog {
        case let .request(request): answer(request, files: nil)
        case let .pin(transfer): dialogs.removeFirst(); Engine.cancel(transfer.id)
        case .pair:
            dialogs.removeFirst()
            pairingCode = nil
            pairingError = nil
            Engine.showPairing(false)
        case .check: dialogs.removeFirst(); findings = nil
        case .address: dialogs.removeFirst(); probing = false; unanswered = nil
        default: dialogs.removeFirst()
        }
    }

    // MARK: History

    /// Sends entries again: to the same device, or to one that is chosen next.
    func sendAgain(_ entries: [HistoryEntry], to device: Device?) {
        var items: [SendItem] = []
        for entry in entries {
            if entry.path == nil { items.append(SendItem(content: .text(entry.name), size: entry.size)) }
            else if let path = entry.path, let url = FileAccess.open(sent: path) { items.append(SendItem(content: .file(url), size: entry.size)) }
        }
        if items.count < entries.count { show(String(localized: "Some files were moved or deleted, or macOS no longer allows access to them.")) }
        guard !items.isEmpty else { return }
        if let device { send(items, to: [device]) } else { selection += items; page = .send }
    }

    func device(_ fingerprint: String) -> Device? { devices.first { $0.id.caseInsensitiveCompare(fingerprint) == .orderedSame } }

    // MARK: Sending

    func add(_ urls: [URL]) {
        var known = Set(selection.map(\.content))
        for url in urls {
            let content = url.isFileURL ? SendItem.Content.file(url) : .text(url.absoluteString)
            guard known.insert(content).inserted else { continue }
            _ = url.isFileURL && url.startAccessingSecurityScopedResource()
            let item = SendItem(content: content, size: url.isFileURL ? nil : Int64(url.absoluteString.utf8.count))
            selection.append(item)
            if url.isFileURL {
                Task {
                    let size = await folderSize(url)
                    if let index = selection.firstIndex(where: { $0.id == item.id }) { selection[index].size = size }
                }
            }
        }
        if !urls.isEmpty { page = .send }
    }

    func add(text: String) {
        guard !text.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty else { return }
        selection.append(SendItem(content: .text(text), size: Int64(text.utf8.count)))
        page = .send
    }

    func add(_ items: [DroppedItem]) {
        add(items.compactMap { if case let .url(url) = $0 { url } else { nil } })
        for case let .text(text) in items { add(text: text) }
    }

    /// Lets the user pick files and folders. Without a device they are added to the selection.
    func chooseFiles(for device: Device? = nil) {
        let panel = NSOpenPanel()
        panel.canChooseDirectories = true
        panel.allowsMultipleSelection = true
        panel.message = device.map { String(localized: "Choose files or folders to send to \($0.name).") } ?? String(localized: "Choose files or folders to send.")
        panel.prompt = device == nil ? String(localized: "Add") : String(localized: "Send")
        guard panel.runModal() == .OK else { return }
        if let device { send(panel.urls.map { SendItem(content: .file($0)) }, to: [device]) }
        else { add(panel.urls) }
    }

    func paste() {
        let pasteboard = NSPasteboard.general
        if let urls = pasteboard.readObjects(forClasses: [NSURL.self], options: [.urlReadingFileURLsOnly: true]) as? [URL], !urls.isEmpty {
            return add(urls)
        }
        if let text = pasteboard.string(forType: .string) { return add(text: text) }
        guard let image = NSImage(pasteboard: pasteboard)?.tiffRepresentation.flatMap(NSBitmapImageRep.init),
              let png = image.representation(using: .png, properties: [:]) else { return NSSound.beep() }
        let name = String(localized: "Pasted image") + " \(Date.now.formatted(.verbatim("\(year: .defaultDigits)-\(month: .twoDigits)-\(day: .twoDigits) \(hour: .twoDigits(clock: .twentyFourHour, hourCycle: .zeroBased)).\(minute: .twoDigits).\(second: .twoDigits)", timeZone: .current, calendar: .current))).png"
        let url = URL.temporaryDirectory.appending(path: name)
        do { try png.write(to: url); add([url]) } catch { show(error.localizedDescription) }
    }

    func send(_ items: [SendItem], to devices: [Device]) {
        guard !items.isEmpty else { return }
        for device in devices {
            let transfer = add(Transfer(id: UUID().uuidString, incoming: false, device: device))
            transfer.items = items
            transfer.total = items.reduce(0) { $0 + ($1.size ?? 0) }
            page = .transfer(transfer.id)
            Engine.send(transfer.id, to: device, items: items.map(\.engineItem))
        }
        targets = nil
    }

    /// Sends the selection, or asks for files when it is empty.
    func pick(_ device: Device) {
        if targets != nil { toggleTarget(device) }
        else if selection.isEmpty { chooseFiles(for: device) } else { send(selection, to: [device]) }
    }

    func toggleTarget(_ device: Device) {
        var chosen = targets ?? []
        if chosen.remove(device.id) == nil { chosen.insert(device.id) }
        targets = chosen
    }

    func sendToTargets() { send(selection, to: devices.filter { targets?.contains($0.id) == true }) }

    func sendAgain(_ transfer: Transfer) {
        let device = device(transfer.device.id) ?? transfer.device
        remove(transfer)
        send(transfer.items, to: [device])
    }

    func remove(_ transfer: Transfer) {
        guard transfer.state.ended else { return }
        transfers.removeAll { $0.id == transfer.id }
        if page == .transfer(transfer.id) { page = transfer.incoming ? .receive : .send }
    }

    func probe(_ text: String) {
        guard let address = Address(typed: text) else { return }
        probing = true
        unanswered = nil
        Engine.probe(address)
    }

    /// Links from the widgets, the share menu and pairing codes. Other apps and websites can open them too,
    /// so they only prepare something, and the user decides.
    func open(link: URL) {
        let values = URLComponents(url: link, resolvingAgainstBaseURL: false)?.queryItems ?? []
        func value(_ name: String) -> String? { values.first { $0.name == name }?.value }
        openWindow()
        NSApp.activate()
        switch link.host() {
        case "pair": present(.pair(link.absoluteString))
        case "add": if let text = value("text") { add(text: text) }
        case "send":
            page = .send
            if let device = value("to").flatMap(device) { pick(device) }
        default: break
        }
    }
}

extension Address {
    /// An address from a text field, with or without a port.
    init?(typed text: String) {
        host = text.trimmingCharacters(in: .whitespaces)
        port = SharedSettings.defaultPort
        // An IPv6 address has several colons and no port.
        if host.count(where: { $0 == ":" }) == 1, let colon = host.firstIndex(of: ":"), let value = Int(host[host.index(after: colon)...]), (1...65535).contains(value) {
            port = value
            host = String(host[..<colon])
        }
        guard !host.isEmpty else { return nil }
    }
}

/// The size of a file, or of everything in a folder.
@concurrent nonisolated private func folderSize(_ url: URL) async -> Int64 {
    let keys: Set<URLResourceKey> = [.isRegularFileKey, .fileSizeKey]
    let size = { (url: URL) in
        let values = try? url.resourceValues(forKeys: keys)
        return values?.isRegularFile == true ? Int64(values?.fileSize ?? 0) : 0
    }
    guard url.hasDirectoryPath, let files = FileManager.default.enumerator(at: url, includingPropertiesForKeys: Array(keys)) else { return size(url) }
    var total: Int64 = 0
    while let file = files.nextObject() as? URL { total += size(file) }
    return total
}
