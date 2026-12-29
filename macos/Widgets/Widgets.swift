import AppIntents
import SwiftUI
import WidgetKit

@main
struct LocalSendWidgets: WidgetBundle {
    var body: some Widget {
        DevicesWidget()
        SendControl()
    }
}

// MARK: Desktop and Notification Center

struct DevicesEntry: TimelineEntry {
    let date: Date
    let devices: [SharedDevice]
}

/// The app reloads the widgets when a device comes or goes.
struct DevicesProvider: TimelineProvider {
    private static let samples = [SharedDevice(id: "1", name: "iPhone", symbol: "iphone", online: true), SharedDevice(id: "2", name: "MacBook", symbol: "macbook", online: true)]

    func placeholder(in context: Context) -> DevicesEntry { DevicesEntry(date: .now, devices: Self.samples) }

    func getSnapshot(in context: Context, completion: @escaping (DevicesEntry) -> Void) {
        let devices = SharedDevice.load()
        completion(DevicesEntry(date: .now, devices: devices.isEmpty && context.isPreview ? Self.samples : devices))
    }

    func getTimeline(in context: Context, completion: @escaping (Timeline<DevicesEntry>) -> Void) {
        completion(Timeline(entries: [DevicesEntry(date: .now, devices: SharedDevice.load())], policy: .never))
    }
}

struct DevicesWidget: Widget {
    var body: some WidgetConfiguration {
        StaticConfiguration(kind: "devices", provider: DevicesProvider()) { DevicesView(entry: $0).containerBackground(.background, for: .widget) }
            .configurationDisplayName("Favorite Devices")
            .description("Send files to a favorite with one click.")
            .supportedFamilies([.systemSmall, .systemMedium, .systemLarge])
    }
}

private struct DevicesView: View {
    @Environment(\.widgetFamily) private var family
    let entry: DevicesEntry

    var body: some View {
        let devices = entry.devices.prefix(family == .systemSmall ? 1 : family == .systemMedium ? 4 : 8)
        if devices.isEmpty {
            VStack(spacing: 6) {
                Image(systemName: "star").font(.title2).foregroundStyle(.tint)
                Text("Make a device a favorite in LocalSend.").font(.caption).foregroundStyle(.secondary).multilineTextAlignment(.center)
            }
        } else if family == .systemSmall {
            // A small widget is one button.
            tile(devices[0], size: 52).widgetURL(devices[0].link)
        } else {
            LazyVGrid(columns: Array(repeating: GridItem(.flexible(), spacing: 8), count: 4), spacing: 16) {
                ForEach(devices) { device in Link(destination: device.link) { tile(device, size: 46) } }
            }
        }
    }

    private func tile(_ device: SharedDevice, size: Double) -> some View {
        VStack(spacing: 6) {
            Image(systemName: device.symbol).font(.system(size: size * 0.46, weight: .medium)).foregroundStyle(.tint).widgetAccentable()
                .frame(width: size, height: size).background(.tint.opacity(0.15), in: .circle)
            Text(device.name).font(.caption.weight(.medium)).lineLimit(1)
            if family == .systemSmall { Text(device.online ? "Nearby" : "Not nearby").font(.caption2).foregroundStyle(.secondary) }
        }
        .frame(maxWidth: .infinity).opacity(device.online ? 1 : 0.5)
    }
}

// MARK: Control Center

struct ControlDevice: AppEntity {
    static let typeDisplayRepresentation = TypeDisplayRepresentation(name: "Device")
    static let defaultQuery = ControlDeviceQuery()
    let id: String
    let name: String
    let symbol: String
    var displayRepresentation: DisplayRepresentation { DisplayRepresentation(title: "\(name)", image: .init(systemName: symbol)) }

    init(_ device: SharedDevice) { (id, name, symbol) = (device.id, device.name, device.symbol) }
}

struct ControlDeviceQuery: EntityQuery {
    func entities(for identifiers: [String]) async throws -> [ControlDevice] { SharedDevice.load().filter { identifiers.contains($0.id) }.map(ControlDevice.init) }
    func suggestedEntities() async throws -> [ControlDevice] { SharedDevice.load().map(ControlDevice.init) }
}

struct ChooseDeviceIntent: ControlConfigurationIntent {
    static let title: LocalizedStringResource = "Send with LocalSend"
    @Parameter(title: "Device") var device: ControlDevice?
}

struct OpenLocalSendIntent: AppIntent {
    static let title: LocalizedStringResource = "Send with LocalSend"
    static let isDiscoverable = false
    static let openAppWhenRun = true
    @Parameter(title: "Device") var device: String?

    init() {}
    init(device: String?) { self.device = device }

    func perform() async throws -> some IntentResult & OpensIntent {
        .result(opensIntent: OpenURLIntent(URL(string: "localsend-native://send" + (device.map { "?to=" + $0 } ?? ""))!))
    }
}

struct SendControl: ControlWidget {
    var body: some ControlWidgetConfiguration {
        AppIntentControlConfiguration(kind: "send", intent: ChooseDeviceIntent.self) { configuration in
            ControlWidgetButton(action: OpenLocalSendIntent(device: configuration.device?.id)) {
                Label { Text(configuration.device?.name ?? String(localized: "Send Files")) } icon: { Image(systemName: configuration.device?.symbol ?? "paperplane.fill") }
            }
        }
        .displayName("Send with LocalSend")
        .description("Opens LocalSend to send files, also to one favorite.")
    }
}
