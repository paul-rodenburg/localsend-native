import AppKit
import UniformTypeIdentifiers

/// Hands shared items to the app, which asks for the device. Launch Services passes the access to the files along.
@objc(ShareController)
final class ShareController: NSViewController {
    override func loadView() {
        // The share service needs a view, although nothing is shown.
        view = NSView(frame: .zero)
        guard let context = extensionContext else { return }
        Task {
            let items = context.inputItems.compactMap { $0 as? NSExtensionItem }
            var urls: [URL] = []
            for provider in items.flatMap({ $0.attachments ?? [] }) { if let url = await Self.load(provider) { urls.append(url) } }
            if urls.isEmpty, let text = items.lazy.compactMap(\.attributedContentText?.string).first(where: { !$0.isEmpty }), let link = Self.link(text) { urls = [link] }
            guard !urls.isEmpty else { return context.cancelRequest(withError: CocoaError(.userCancelled)) }
            // PlugIns is in Contents, which is in the app.
            let app = Bundle.main.bundleURL.deletingLastPathComponent().deletingLastPathComponent().deletingLastPathComponent()
            // The extension can end as soon as it completes the request, so this waits.
            do {
                _ = try await NSWorkspace.shared.open(urls, withApplicationAt: app, configuration: NSWorkspace.OpenConfiguration())
                context.completeRequest(returningItems: nil)
            } catch { context.cancelRequest(withError: error) }
        }
    }

    /// Text and web links travel in a link to the app.
    private static func link(_ text: String) -> URL? {
        var link = URLComponents(string: "localsend-native://add")!
        link.queryItems = [URLQueryItem(name: "text", value: text)]
        return link.url
    }

    private static func load(_ provider: NSItemProvider) async -> URL? {
        if provider.canLoadObject(ofClass: URL.self) {
            let url = await withCheckedContinuation { continuation in _ = provider.loadObject(ofClass: URL.self) { url, _ in continuation.resume(returning: url) } }
            if let url { return url.isFileURL ? url : link(url.absoluteString) }
        }
        if provider.hasItemConformingToTypeIdentifier(UTType.plainText.identifier) {
            let text = await withCheckedContinuation { continuation in _ = provider.loadObject(ofClass: String.self) { text, _ in continuation.resume(returning: text) } }
            return text.flatMap(link)
        }
        // Photos has no file for its items, but writes a temporary one. That is gone after this call, so it is moved.
        return await withCheckedContinuation { continuation in
            _ = provider.loadFileRepresentation(forTypeIdentifier: UTType.item.identifier) { url, _ in
                guard let url else { return continuation.resume(returning: nil) }
                let folder = URL.temporaryDirectory.appending(path: UUID().uuidString)
                let copy = folder.appending(path: url.lastPathComponent)
                do {
                    try FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)
                    try FileManager.default.copyItem(at: url, to: copy)
                    continuation.resume(returning: copy)
                } catch { continuation.resume(returning: nil) }
            }
        }
    }
}
