import Foundation

/// The sandbox forgets which files the user chose. Bookmarks bring the access back after a restart.
enum FileAccess {
    /// Why the access is needed, and with that how long it is kept.
    private enum Store: String { case folders = "folderBookmarks", queue = "queueBookmarks", sent = "sentBookmarks" }
    private static let sentLimit = 300
    private static var opened = Set<String>()

    private static func load<T: Decodable>(_ store: Store) -> T? {
        UserDefaults.standard.data(forKey: store.rawValue).flatMap { try? PropertyListDecoder().decode(T.self, from: $0) }
    }

    private static func save(_ value: some Encodable, _ store: Store) {
        UserDefaults.standard.set(try? PropertyListEncoder().encode(value), forKey: store.rawValue)
    }

    private static func bookmark(_ url: URL) -> Data? { try? url.bookmarkData(options: .withSecurityScope) }

    @discardableResult private static func open(_ bookmark: Data) -> URL? {
        var stale = false
        guard let url = try? URL(resolvingBookmarkData: bookmark, options: .withSecurityScope, bookmarkDataIsStale: &stale) else { return nil }
        // Each access has to be started only once.
        if !opened.contains(url.path) {
            guard url.startAccessingSecurityScopedResource() else { return nil }
            opened.insert(url.path)
        }
        return url
    }

    /// Opens the folders of the settings and the files that still have to be sent.
    static func restore() {
        for bookmark in ((load(.folders) ?? [:]) as [String: Data]).values { open(bookmark) }
        for bookmark in ((load(.queue) ?? [:]) as [String: [Data]]).values.joined() { open(bookmark) }
    }

    // MARK: Folders

    static func keep(folder url: URL) {
        var folders: [String: Data] = load(.folders) ?? [:]
        folders[url.path] = bookmark(url)
        save(folders, .folders)
    }

    static func forgetFolders(except used: Set<String>) {
        let folders: [String: Data] = load(.folders) ?? [:]
        let kept = folders.filter { used.contains($0.key) }
        if kept.count != folders.count { save(kept, .folders) }
    }

    static func writable(_ path: String) -> Bool { FileManager.default.isWritableFile(atPath: path) }

    // MARK: Queue

    static func keep(queued id: String, _ urls: [URL]) {
        var queue: [String: [Data]] = load(.queue) ?? [:]
        queue[id] = urls.compactMap(bookmark)
        save(queue, .queue)
    }

    static func forget(queued id: String) {
        var queue: [String: [Data]] = load(.queue) ?? [:]
        if queue.removeValue(forKey: id) != nil { save(queue, .queue) }
    }

    // MARK: Sent files

    private struct Sent: Codable {
        var path: String
        var bookmark: Data
    }

    /// Lets the history send files again.
    static func keep(sent urls: [URL]) {
        let paths = Set(urls.map(\.path))
        let old: [Sent] = load(.sent) ?? []
        let new = urls.compactMap { url in bookmark(url).map { Sent(path: url.path, bookmark: $0) } }
        save(Array((new + old.filter { !paths.contains($0.path) }).prefix(sentLimit)), .sent)
    }

    /// A sent file can be inside of a folder that was sent.
    static func open(sent path: String) -> URL? {
        if FileManager.default.isReadableFile(atPath: path) { return URL(filePath: path) }
        let sent: [Sent] = load(.sent) ?? []
        guard let match = sent.first(where: { path == $0.path || path.hasPrefix($0.path + "/") }), open(match.bookmark) != nil else { return nil }
        return FileManager.default.isReadableFile(atPath: path) ? URL(filePath: path) : nil
    }
}
