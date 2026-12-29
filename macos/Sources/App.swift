import AppKit
import SwiftUI

@main
struct LocalSendApp: App {
    @NSApplicationDelegateAdaptor private var delegate: Delegate
    private let model = AppModel.shared

    var body: some Scene {
        // The delegate opens this window, because a start at login can be hidden.
        Window("LocalSend", id: "main") {
            MainView().environment(model).environment(model.preferences)
        }
        .defaultSize(width: 960, height: 660)
        .windowToolbarStyle(.unified)
        .defaultLaunchBehavior(.suppressed)
        .restorationBehavior(.disabled)
        .commands { AppCommands(model: model) }

        // A normal window, because the Settings scene has no room for a sidebar with a toolbar.
        Window("Settings", id: "settings") {
            SettingsView().environment(model).environment(model.preferences)
        }
        .defaultSize(width: SettingsView.width, height: 640)
        .windowResizability(.contentSize)
        .windowToolbarStyle(.unified)
        .defaultLaunchBehavior(.suppressed)
        .restorationBehavior(.disabled)
        .commandsRemoved()
    }
}

final class Delegate: NSObject, NSApplicationDelegate {
    private var model: AppModel { .shared }
    private let statusItem = StatusItem()

    func applicationDidFinishLaunching(_ notification: Notification) {
        let event = NSAppleEventManager.shared().currentAppleEvent
        let atLogin = event?.eventID == kAEOpenApplication && event?.paramDescriptor(forKeyword: keyAEPropData)?.enumCodeValue == keyAELaunchedAsLogInItem
        NSApp.servicesProvider = self
        Notifications.start()
        model.start()
        model.updates.start()
        statusItem.follow(model.preferences)
        if !atLogin || !model.preferences.app.startHidden { model.openWindow() }
    }

    /// Files from Finder and the share menu, and links from widgets.
    func application(_ application: NSApplication, open urls: [URL]) {
        let files = urls.filter(\.isFileURL)
        if !files.isEmpty {
            model.openWindow()
            model.add(files)
        }
        for link in urls where link.scheme == "localsend-native" { model.open(link: link) }
    }

    /// The Dock icon brings the window back.
    func applicationShouldHandleReopen(_ sender: NSApplication, hasVisibleWindows: Bool) -> Bool {
        if !hasVisibleWindows { model.openWindow() }
        return !hasVisibleWindows
    }

    /// Services menu, and text dropped on the Dock icon.
    @objc func sendItems(_ pasteboard: NSPasteboard, userData: String?, error: AutoreleasingUnsafeMutablePointer<NSString?>) {
        let urls = pasteboard.readObjects(forClasses: [NSURL.self], options: [.urlReadingFileURLsOnly: true]) as? [URL] ?? []
        if !urls.isEmpty { model.add(urls) }
        else if let text = pasteboard.string(forType: .string) { model.add(text: text) }
        model.openWindow()
        NSApp.activate()
    }

    func applicationShouldTerminateAfterLastWindowClosed(_ sender: NSApplication) -> Bool { !model.preferences.app.keepRunning }

    func applicationShouldTerminate(_ sender: NSApplication) -> NSApplication.TerminateReply {
        guard !model.active.isEmpty else { return .terminateNow }
        let alert = NSAlert()
        alert.messageText = String(localized: "Quit while files are being transferred?")
        alert.informativeText = String(localized: "The transfers will be cancelled.")
        alert.addButton(withTitle: String(localized: "Quit"))
        alert.addButton(withTitle: String(localized: "Keep Transferring"))
        guard alert.runModal() == .alertFirstButtonReturn else { return .terminateCancel }
        // Tells the other devices before the connections break.
        model.active.forEach { Engine.cancel($0.id) }
        DispatchQueue.main.asyncAfter(deadline: .now() + 0.5) { NSApp.reply(toApplicationShouldTerminate: true) }
        return .terminateLater
    }
}

struct AppCommands: Commands {
    let model: AppModel
    @Environment(\.openWindow) private var openWindow

    var body: some Commands {
        // The menus exist before any window does.
        let _ = model.showWindow = { openWindow(id: $0) }
        CommandGroup(replacing: .appSettings) {
            Button("Settings…", systemImage: "gearshape") { model.openSettings() }.keyboardShortcut(",")
        }
        CommandGroup(after: .appInfo) {
            Button("Check for Updates…", systemImage: "arrow.triangle.2.circlepath") {
                model.openSettings(.updates)
                if !model.updates.found { model.updates.advance() }
            }
        }
        CommandGroup(replacing: .newItem) { ForEach(Action.file) { ActionButton(action: $0, model: model) } }
        CommandGroup(before: .sidebar) {
            ForEach(Action.pages) { ActionButton(action: $0, model: model) }
            Divider()
            ForEach(Action.devices) { ActionButton(action: $0, model: model) }
            Button("Check the Connection…", systemImage: "stethoscope") { model.openWindow(); model.dialogs.append(.check) }
            Divider()
        }
        CommandGroup(replacing: .help) {
            Link("LocalSend Help", destination: URL(string: "https://localsend.org")!)
            Link("Report an Issue", destination: MacRelease.page.deletingLastPathComponent().appending(path: "issues"))
        }
    }
}
