import AppKit
import Observation
import SwiftUI

/// The menu bar icon. MenuBarExtra cannot take dropped files, so this uses AppKit.
final class StatusItem: NSObject, NSWindowDelegate, NSDraggingDestination {
    private var item: NSStatusItem?
    private var dropped: [URL] = []

    /// Shows or hides the icon with the setting.
    func follow(_ preferences: Preferences) {
        let visible = withObservationTracking { preferences.app.menuBar } onChange: { [weak self] in
            Task { @MainActor in self?.follow(preferences) }
        }
        if visible, item == nil { insert() }
        else if !visible, let item { NSStatusBar.system.removeStatusItem(item); self.item = nil }
    }

    private func insert() {
        let item = NSStatusBar.system.statusItem(withLength: NSStatusItem.squareLength)
        item.button?.image = NSImage(named: "MenuBar")
        item.button?.setAccessibilityLabel("LocalSend")
        let model = AppModel.shared
        item.menu = NSHostingMenu(rootView: StatusMenu().environment(model).environment(model.preferences))
        // The window of the button asks its delegate about drags.
        item.button?.window?.registerForDraggedTypes([.fileURL, .URL, .string])
        item.button?.window?.delegate = self
        self.item = item
    }

    // MARK: Dropping

    func draggingEntered(_ sender: any NSDraggingInfo) -> NSDragOperation {
        item?.button?.highlight(true)
        return .copy
    }

    func draggingExited(_ sender: (any NSDraggingInfo)?) { item?.button?.highlight(false) }
    func draggingEnded(_ sender: any NSDraggingInfo) { item?.button?.highlight(false) }

    func performDragOperation(_ sender: any NSDraggingInfo) -> Bool {
        let model = AppModel.shared
        let pasteboard = sender.draggingPasteboard
        if let urls = pasteboard.readObjects(forClasses: [NSURL.self]) as? [URL], !urls.isEmpty { model.add(urls) }
        else if let text = pasteboard.string(forType: .string) { model.add(text: text) }
        else { return false }
        // The menu would block the app that the files come from.
        DispatchQueue.main.async { self.chooseDevice() }
        return true
    }

    /// Asks where the dropped files go.
    private func chooseDevice() {
        guard let button = item?.button else { return }
        let model = AppModel.shared
        let menu = NSMenu()
        menu.addItem(.sectionHeader(title: String(localized: "Send To")))
        for device in model.devices where device.online {
            let entry = NSMenuItem(title: device.name, action: #selector(send), keyEquivalent: "")
            entry.target = self
            entry.representedObject = device.id
            entry.image = NSImage(systemSymbolName: device.symbol, accessibilityDescription: nil)
            menu.addItem(entry)
        }
        if !model.devices.contains(where: \.online) { menu.addItem(NSMenuItem(title: String(localized: "No Devices Nearby"), action: nil, keyEquivalent: "")) }
        menu.addItem(.separator())
        let more = NSMenuItem(title: String(localized: "Choose in LocalSend…"), action: #selector(openApp), keyEquivalent: "")
        more.target = self
        menu.addItem(more)
        menu.popUp(positioning: nil, at: NSPoint(x: 0, y: button.bounds.height + 5), in: button)
    }

    @objc private func send(_ sender: NSMenuItem) {
        let model = AppModel.shared
        guard let id = sender.representedObject as? String, let device = model.device(id) else { return }
        model.send(model.selection, to: [device])
        model.selection = []
    }

    @objc private func openApp() {
        AppModel.shared.openWindow()
        NSApp.activate()
    }
}

struct StatusMenu: View {
    @Environment(AppModel.self) private var model
    @Environment(Preferences.self) private var preferences

    var body: some View {
        @Bindable var preferences = preferences
        Button("Open LocalSend", systemImage: "macwindow", action: open)
        Divider()
        Section("Send Files To") {
            if model.devices.isEmpty { Text("No Devices Nearby") }
            ForEach(model.devices) { device in
                Button(device.name, systemImage: device.symbol) {
                    open()
                    model.chooseFiles(for: device)
                }
            }
        }
        Divider()
        Picker("Visible To", systemImage: "eye", selection: $preferences.shared.visibility) {
            ForEach(Visibility.allCases) { Text($0.title).tag($0) }
        }
        Picker("Accept Automatically", systemImage: "tray.and.arrow.down", selection: $preferences.shared.accept) {
            ForEach(AutoAccept.allCases) { Text($0.title).tag($0) }
        }
        Button("Open \(preferences.destination.lastPathComponent)", systemImage: "folder") { NSWorkspace.shared.open(preferences.destination) }
        Divider()
        Button("Settings…", systemImage: "gearshape") { model.openSettings() }
        Button("Quit LocalSend", systemImage: "power") { NSApp.terminate(nil) }
    }

    private func open() {
        model.openWindow()
        NSApp.activate()
    }
}
