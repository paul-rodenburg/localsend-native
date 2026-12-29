import AppKit
import CoreTransferable
import QuickLookThumbnailing
import SwiftUI
import UniformTypeIdentifiers
import UserNotifications

/// Files, links and text can all be dropped.
nonisolated enum DroppedItem: Transferable {
    case url(URL), text(String)

    static var transferRepresentation: some TransferRepresentation {
        ProxyRepresentation(importing: { (url: URL) in DroppedItem.url(url) })
        ProxyRepresentation(importing: { (text: String) in DroppedItem.text(text) })
    }
}

/// The preview of a file, or its icon until the preview is ready.
struct FileIcon: View {
    let url: URL?
    var name = ""
    var size = 32.0
    @State private var thumbnail: NSImage?
    @Environment(\.displayScale) private var scale

    var body: some View {
        Image(nsImage: thumbnail ?? icon).resizable().scaledToFit()
            .clipShape(.rect(cornerRadius: thumbnail == nil ? 0 : size / 9))
            .overlay { if thumbnail != nil { RoundedRectangle(cornerRadius: size / 9).strokeBorder(.separator) } }
            .frame(width: size, height: size).accessibilityHidden(true)
            .task(id: url) {
                thumbnail = nil
                guard let url, !url.hasDirectoryPath else { return }
                let request = QLThumbnailGenerator.Request(fileAt: url, size: CGSize(width: size, height: size), scale: scale, representationTypes: .thumbnail)
                thumbnail = try? await QLThumbnailGenerator.shared.generateBestRepresentation(for: request).nsImage
            }
    }

    private var icon: NSImage {
        if let url, FileManager.default.fileExists(atPath: url.path) { return NSWorkspace.shared.icon(forFile: url.path) }
        return NSWorkspace.shared.icon(for: UTType(filenameExtension: (name as NSString).pathExtension) ?? .data)
    }
}

/// The round symbol of a device.
struct DeviceIcon: View {
    let device: Device
    var size = 44.0

    var body: some View {
        Image(systemName: device.symbol).font(.system(size: size * 0.46, weight: .medium)).foregroundStyle(.tint)
            .frame(width: size, height: size).background(.tint.opacity(0.14), in: .circle).accessibilityHidden(true)
    }
}

func copyToPasteboard(_ text: String) {
    NSPasteboard.general.clearContents()
    NSPasteboard.general.setString(text, forType: .string)
}

/// Draws a progress bar over the Dock icon.
enum DockProgress {
    private final class Tile: NSView {
        var value = 0.0
        override func draw(_ dirtyRect: NSRect) {
            NSApp.applicationIconImage.draw(in: bounds)
            let track = NSRect(x: bounds.width * 0.14, y: bounds.height * 0.13, width: bounds.width * 0.72, height: bounds.height * 0.09)
            func bar(_ rect: NSRect, _ color: NSColor) {
                color.setFill()
                NSBezierPath(roundedRect: rect, xRadius: rect.height / 2, yRadius: rect.height / 2).fill()
            }
            bar(track.insetBy(dx: -2, dy: -2), .black.withAlphaComponent(0.55))
            var filled = track
            filled.size.width = max(track.height, track.width * value)
            bar(filled, .white)
        }
    }

    private static let tile = Tile()

    static func show(_ value: Double?) {
        guard let value else {
            if NSApp.dockTile.contentView != nil { NSApp.dockTile.contentView = nil; NSApp.dockTile.display() }
            return
        }
        tile.value = value
        NSApp.dockTile.contentView = tile
        NSApp.dockTile.display()
    }
}

/// Notifications appear while the app is in the background.
enum Notifications {
    private final class Handler: NSObject, UNUserNotificationCenterDelegate {
        nonisolated func userNotificationCenter(_ center: UNUserNotificationCenter, didReceive response: UNNotificationResponse) async {
            let action = response.actionIdentifier
            let content = response.notification.request.content
            let id = response.notification.request.identifier
            let path = content.userInfo["path"] as? String
            let text = content.body
            await MainActor.run {
                switch action {
                case "accept", "decline": AppModel.shared.answer(id, accept: action == "accept")
                case "show": if let path { NSWorkspace.shared.activateFileViewerSelecting([URL(filePath: path)]) }
                case "copy": copyToPasteboard(text)
                default:
                    AppModel.shared.openWindow()
                    NSApp.activate()
                }
            }
        }
    }

    private static let handler = Handler()
    private static var center: UNUserNotificationCenter { .current() }

    static func start() {
        center.delegate = handler
        let actions = [("request", [("accept", String(localized: "Accept")), ("decline", String(localized: "Decline"))]), ("received", [("show", String(localized: "Show in Finder"))]), ("message", [("copy", String(localized: "Copy"))])]
        center.setNotificationCategories(Set(actions.map { category, actions in
            UNNotificationCategory(identifier: category, actions: actions.map { UNNotificationAction(identifier: $0, title: $1) }, intentIdentifiers: [])
        }))
    }

    static func remove(_ id: String) { center.removeDeliveredNotifications(withIdentifiers: [id]) }

    static func request(_ request: IncomingRequest) {
        let size = bytes(request.files.reduce(0) { $0 + $1.size })
        let what = request.files.count == 1 ? request.files[0].name : fileCount(request.files.count)
        post(request.id, "request", request.device.name, String(localized: "Wants to send you \(what) (\(size))."))
    }

    static func message(_ request: IncomingRequest) { post(request.id, "message", request.device.name, request.message ?? "") }

    static func ended(_ transfer: Transfer) {
        // The user knows about these.
        guard transfer.state != .cancelled, transfer.state != .queued else { return }
        let path = transfer.savedURLs.first?.path
        post(transfer.id, path == nil ? "" : "received", transfer.title, transfer.error ?? transfer.details, path: path)
    }

    private static func post(_ id: String, _ category: String, _ title: String, _ body: String, path: String? = nil) {
        guard AppModel.shared.preferences.app.notifications, !NSApp.isActive else { return }
        let content = UNMutableNotificationContent()
        content.title = title
        content.body = body
        content.categoryIdentifier = category
        content.sound = .default
        content.userInfo = path.map { ["path": $0] } ?? [:]
        let request = UNNotificationRequest(identifier: id, content: content, trigger: nil)
        Task {
            guard (try? await center.requestAuthorization(options: [.alert, .sound])) == true else { return }
            try? await center.add(request)
        }
    }
}
