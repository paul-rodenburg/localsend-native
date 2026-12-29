import AppKit
import Observation
import os
import Sparkle

nonisolated struct VersionNote: Decodable, Identifiable, Hashable {
    let version: String
    let markdown: String
    var id: String { version }

    static var current: String { Bundle.main.infoDictionary?["CFBundleShortVersionString"] as? String ?? "0.0" }

    /// The notes in versions.md for the Mac, up to the installed version. The bridge reads them, as it does for the Windows app.
    static func history() -> [VersionNote] {
        guard let url = Bundle.main.url(forResource: "versions", withExtension: "md"), let body = try? String(contentsOf: url, encoding: .utf8) else { return [] }
        let notes: [VersionNote] = Engine.ask(["call": "releaseNotes", "markdown": body, "platform": "macOS"]) ?? []
        return notes.filter { $0.version.compare(current, options: .numeric) != .orderedDescending }
    }
}

/// A GitHub release with the two macOS files: the disk image and the signed update feed.
nonisolated struct MacRelease: Decodable, Identifiable, Sendable {
    struct Asset: Decodable { let name: String }
    struct Failure: LocalizedError { var errorDescription: String? { String(localized: "GitHub Releases could not be read.") } }

    let tag_name: String
    let published_at: String?
    let body: String?
    let draft: Bool
    let prerelease: Bool
    let assets: [Asset]
    var id: String { tag_name }

    static let page = URL(string: Bundle.main.infoDictionary?["ReleasesPage"] as? String ?? "https://github.com/paul-rodenburg/localsend-native/releases")!
    private static let api = Bundle.main.infoDictionary?["ReleasesAPI"] as? String ?? "https://api.github.com/repos/paul-rodenburg/localsend-native/releases"

    /// Tags can be shorter than the build version, so the file name decides.
    var build: String? { assets.lazy.compactMap { $0.name.wholeMatch(of: /LocalSend-(\d+\.\d+\.\d+)-macOS\.dmg/).map { String($0.1) } }.first }
    var link: URL { Self.page.appending(path: "tag/" + id) }
    var feed: URL { Self.page.appending(path: "download/\(id)/appcast.xml") }

    static var current: String { Bundle.main.infoDictionary?["CFBundleVersion"] as? String ?? "0.0.0" }
    static func older(_ first: String, _ second: String) -> Bool { first.compare(second, options: .numeric) == .orderedAscending }

    /// Newest first. Releases with only Windows files are left out.
    static func list(prereleases: Bool) async throws -> [MacRelease] {
        var result = [MacRelease]()
        for page in 1... {
            var request = URLRequest(url: URL(string: "\(api)?per_page=100&page=\(page)")!, cachePolicy: .reloadIgnoringLocalCacheData, timeoutInterval: 20)
            request.setValue("application/vnd.github+json", forHTTPHeaderField: "Accept")
            let (data, response) = try await URLSession.shared.data(for: request)
            guard (response as? HTTPURLResponse)?.statusCode == 200 else { throw Failure() }
            let all = try JSONDecoder().decode([MacRelease].self, from: data)
            result += all.filter { release in
                !release.draft && (!release.prerelease || prereleases) && release.build != nil && release.assets.contains { $0.name == "appcast.xml" }
            }
            if all.count < 100 { break }
        }
        return result.sorted { older($1.build!, $0.build!) }
    }
}

/// Shows the updates of Sparkle in the settings instead of in separate windows.
@Observable
final class Updates: NSObject, SPUUserDriver, SPUUpdaterDelegate {
    private static let idle = String(localized: "Check GitHub for a newer version.")
    private static let none = String(localized: "There is no macOS release on GitHub yet.")

    private(set) var status = Updates.idle { didSet { Logger(subsystem: "org.localsend.native", category: "updates").notice("\(self.status, privacy: .public)") } }
    private(set) var button = String(localized: "Check for Updates")
    private(set) var working = false
    private(set) var fraction: Double?
    private(set) var automatic = false
    /// The update that was found.
    private(set) var note: VersionNote?
    /// Only a signed release can replace itself.
    private(set) var installs = false
    var prereleases = UserDefaults.standard.bool(forKey: "prereleases") { didSet { UserDefaults.standard.set(prereleases, forKey: "prereleases") } }

    var found: Bool { action != nil }
    var cancellable: Bool { cancellation != nil }
    private(set) var restarts = false

    private var action: (() -> Void)?
    private var cancellation: (() -> Void)?
    @ObservationIgnored private var updater: SPUUpdater?
    @ObservationIgnored private var feed: String?
    @ObservationIgnored private var expected: UInt64 = 0
    @ObservationIgnored private var received: UInt64 = 0

    func start() {
        guard Bundle.main.object(forInfoDictionaryKey: "SUPublicEDKey") != nil else {
            status = String(localized: "This is a development build. It cannot install updates.")
            return
        }
        let updater = SPUUpdater(hostBundle: .main, applicationBundle: .main, userDriver: self, delegate: self)
        automatic = updater.automaticallyChecksForUpdates
        begin(String(localized: "Checking GitHub…"))
        Task {
            // Sparkle only accepts a check right after its start, so the feed has to be known before.
            let available = automatic ? await findFeed() : false
            do { try updater.start() } catch { return ready(error.localizedDescription) }
            self.updater = updater
            installs = true
            if available, automatic { updater.checkForUpdatesInBackground() } else { ready(automatic ? Self.none : Self.idle) }
            await checkRegularly(updater)
        }
    }

    /// The app can run for weeks, and each release has another feed.
    private func checkRegularly(_ updater: SPUUpdater) async {
        while true {
            try? await Task.sleep(for: .seconds(12 * 3600))
            if automatic, !working, !found, !updater.sessionInProgress, await findFeed(), !working, !updater.sessionInProgress { updater.checkForUpdatesInBackground() }
        }
    }

    func setAutomatic(_ enabled: Bool) {
        guard let updater else { return }
        updater.automaticallyChecksForUpdates = enabled
        updater.automaticallyDownloadsUpdates = enabled
        automatic = enabled
    }

    func cancel() { cancellation?() }

    /// Does what the button says: check, download or restart.
    func advance() {
        guard !working else { return }
        if let action { return action() }
        guard let updater else { return checkDevelopmentBuild() }
        guard updater.canCheckForUpdates else { return }
        begin(String(localized: "Checking GitHub…"))
        Task {
            guard await findFeed() else { return ready(Self.none) }
            updater.checkForUpdates()
        }
    }

    private func checkDevelopmentBuild() {
        begin(String(localized: "Checking GitHub…"))
        Task {
            do {
                guard let latest = try await MacRelease.list(prereleases: prereleases).first, let build = latest.build else { return ready(Self.none) }
                if MacRelease.older(MacRelease.current, build) { note = VersionNote(version: build, markdown: latest.body ?? "") }
                ready(String(localized: "The latest release is \(build). This development build cannot install it."))
            } catch { ready(error.localizedDescription) }
        }
    }

    /// Each macOS release has its own feed. The newest release can be for Windows only, so this looks for the newest one with a feed.
    /// When the list cannot be read, the feed in Info.plist is used.
    private func findFeed() async -> Bool {
        guard let releases = try? await MacRelease.list(prereleases: prereleases) else { return true }
        feed = releases.first?.feed.absoluteString
        return feed != nil
    }

    private func begin(_ message: String) {
        status = message
        working = true
        fraction = nil
        action = nil
    }

    private func ready(_ message: String, button: String = String(localized: "Check for Updates"), action: (() -> Void)? = nil) {
        status = message
        self.button = button
        self.action = action
        working = false
        fraction = nil
        cancellation = nil
    }

    private func save(_ item: SUAppcastItem) { note = VersionNote(version: item.displayVersionString, markdown: item.itemDescription ?? "") }

    private func readyToRestart(_ message: String, action: @escaping () -> Void) {
        restarts = true
        ready(message, button: String(localized: "Restart and Update"), action: action)
    }

    // MARK: SPUUserDriver

    func show(_ request: SPUUpdatePermissionRequest, reply: @escaping (SUUpdatePermissionResponse) -> Void) {
        reply(SUUpdatePermissionResponse(automaticUpdateChecks: automatic, automaticUpdateDownloading: NSNumber(value: automatic), sendSystemProfile: false))
    }

    func showUserInitiatedUpdateCheck(cancellation: @escaping () -> Void) {
        begin(String(localized: "Checking GitHub…"))
        self.cancellation = cancellation
    }

    func showUpdateFound(with item: SUAppcastItem, state: SPUUserUpdateState, reply: @escaping (SPUUserUpdateChoice) -> Void) {
        save(item)
        let version = item.displayVersionString
        if item.isInformationOnlyUpdate {
            ready(String(localized: "Version \(version) is available on GitHub."))
            return reply(.dismiss)
        }
        switch state.stage {
        case .installing: readyToRestart(String(localized: "Version \(version) is ready to install.")) { reply(.install) }
        case .downloaded: ready(String(localized: "Version \(version) has been downloaded."), button: String(localized: "Prepare Update")) { reply(.install) }
        default: ready(String(localized: "Version \(version) is available."), button: String(localized: "Download Update")) { reply(.install) }
        }
    }

    func showUpdateReleaseNotes(with downloadData: SPUDownloadData) {}
    func showUpdateReleaseNotesFailedToDownloadWithError(_ error: any Error) {}

    func showUpdateNotFoundWithError(_ error: any Error, acknowledgement: @escaping () -> Void) {
        note = nil
        ready(error.localizedDescription)
        acknowledgement()
    }

    func showUpdaterError(_ error: any Error, acknowledgement: @escaping () -> Void) {
        restarts = false
        ready(error.localizedDescription)
        acknowledgement()
    }

    func showDownloadInitiated(cancellation: @escaping () -> Void) {
        received = 0
        expected = 0
        begin(String(localized: "Downloading the update…"))
        self.cancellation = cancellation
    }

    func showDownloadDidReceiveExpectedContentLength(_ expectedContentLength: UInt64) { expected = expectedContentLength }

    func showDownloadDidReceiveData(ofLength length: UInt64) {
        received += length
        if expected > 0 { fraction = min(1, Double(received) / Double(expected)) }
    }

    func showDownloadDidStartExtractingUpdate() {
        cancellation = nil
        begin(String(localized: "Verifying the update…"))
    }

    func showExtractionReceivedProgress(_ progress: Double) { fraction = progress }

    func showReady(toInstallAndRelaunch reply: @escaping (SPUUserUpdateChoice) -> Void) {
        readyToRestart(String(localized: "Version \(note?.version ?? "") is ready to install.")) { reply(.install) }
    }

    func showInstallingUpdate(withApplicationTerminated applicationTerminated: Bool, retryTerminatingApplication: @escaping () -> Void) {
        // The person can decline to quit during a transfer.
        if applicationTerminated { begin(String(localized: "Installing the update…")) }
        else { readyToRestart(String(localized: "Version \(note?.version ?? "") is ready to install."), action: retryTerminatingApplication) }
    }

    func showUpdateInstalledAndRelaunched(_ relaunched: Bool, acknowledgement: @escaping () -> Void) {
        restarts = false
        ready(String(localized: "The update was installed."))
        acknowledgement()
    }

    func dismissUpdateInstallation() { if working { ready(status) } }

    // MARK: SPUUpdaterDelegate

    func feedURLString(for updater: SPUUpdater) -> String? { feed }
    func updater(_ updater: SPUUpdater, didFindValidUpdate item: SUAppcastItem) { save(item) }

    func updater(_ updater: SPUUpdater, willInstallUpdateOnQuit item: SUAppcastItem, immediateInstallationBlock install: @escaping () -> Void) -> Bool {
        save(item)
        readyToRestart(String(localized: "Version \(item.displayVersionString) will be installed when you quit.")) { [weak self] in
            self?.begin(String(localized: "Installing the update…"))
            install()
        }
        return true
    }

    func updater(_ updater: SPUUpdater, didFinishUpdateCycleFor updateCheck: SPUUpdateCheck, error: (any Error)?) {
        if let error {
            restarts = false
            // An up-to-date app is also reported as an error.
            ready(error.localizedDescription)
        } else if !restarts, action == nil { ready(Self.idle) }
    }
}
