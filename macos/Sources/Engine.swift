import Foundation
import LocalSendBridge

// Mirrors bridge/src/protocol.rs.

nonisolated struct Address: Codable, Hashable, Sendable {
    var host: String
    var port: Int
    var https = true
}

nonisolated struct Device: Codable, Hashable, Identifiable, Sendable {
    var fingerprint: String
    /// The nickname, or else the alias.
    var name: String
    var alias: String
    var model: String?
    var kind: String
    /// A name of `DeviceSymbol`, or empty.
    var icon: String
    var address: Address?
    var favorite: Bool
    var paired: Bool
    var online: Bool
    var id: String { fingerprint }
}

/// What the user decided about a device.
nonisolated struct KnownDevice: Codable, Hashable, Identifiable, Sendable {
    var fingerprint: String
    var alias = ""
    var model: String?
    var kind = "desktop"
    var address: Address?
    var favorite = false
    var blocked = false
    var paired = false
    var nickname = ""
    var icon = ""
    /// `nil` follows the settings.
    var accept: Bool?
    var folder: String?
    var id: String { fingerprint }
    var name: String { nickname.isEmpty ? alias : nickname }

    init(_ device: Device) {
        fingerprint = device.fingerprint
        alias = device.alias
        model = device.model
        kind = device.kind
        address = device.address
    }
}

nonisolated enum AutoAccept: String, Codable, CaseIterable, Identifiable { case off, favorites, everyone; var id: Self { self } }
nonisolated enum NameSource: String, Codable, CaseIterable, Identifiable { case computer, custom, random; var id: Self { self } }
nonisolated enum Visibility: String, Codable, CaseIterable, Identifiable { case everyone, favorites, hidden; var id: Self { self } }
nonisolated enum FileKind: String, Codable, CaseIterable, Identifiable { case photos, videos, audio, documents, archives; var id: Self { self } }

nonisolated struct FolderRule: Codable, Hashable, Identifiable, Sendable {
    var kind: FileKind
    var folder: String
    var id: FileKind { kind }
}

nonisolated struct NetworkRule: Codable, Hashable, Identifiable, Sendable {
    var id: String
    var name: String
    var visibility: Visibility
}

nonisolated struct NetworkName: Codable, Hashable, Sendable {
    var id: String
    var name: String
}

nonisolated struct Watch: Codable, Hashable, Sendable {
    var folder: String
    var fingerprint: String
}

/// The settings that the engine stores and that the Windows app shares.
nonisolated struct SharedSettings: Codable, Equatable, Sendable {
    static let defaultPort = 53317
    var nameSource = NameSource.computer
    var customName = ""
    var randomName = ""
    var port = defaultPort
    var encryption = true
    var requirePin = false
    var pin = ""
    var verifyChecksums = true
    var createChecksums = false
    var discoveryTimeout = 500
    /// Only uses what the original LocalSend app has.
    var compatibility = false
    var accept = AutoAccept.off
    var destination: String?
    var senderFolders = false
    var folderRules: [FolderRule] = []
    var keepHistory = true
    var visibility = Visibility.everyone
    var networkRules: [NetworkRule] = []
    var newNetworks: Visibility?
    var convertPhotos = false
    /// Kilobytes per second, 0 is unlimited.
    var speedLimit = 0
    var watch: Watch?
    var shareClipboard = false

    /// Every folder that the sandbox has to allow.
    var folders: [String] { [destination, watch?.folder].compactMap(\.self) + folderRules.map(\.folder) }
}

nonisolated struct HistoryEntry: Decodable, Identifiable, Hashable, Sendable {
    var id: String
    /// Milliseconds since 1970.
    var date: Int64
    var incoming: Bool
    var name: String
    var device: String
    var fingerprint: String
    var size: Int64
    /// `nil` for a message, whose text is the name.
    var path: String?

    var time: Date { Date(timeIntervalSince1970: Double(date) / 1000) }
    var url: URL? { path.map { URL(filePath: $0) } }
}

nonisolated struct Amount: Decodable, Hashable, Sendable {
    var sent: Int64 = 0
    var received: Int64 = 0
    var sentFiles: Int64 = 0
    var receivedFiles: Int64 = 0
}

nonisolated struct DeviceAmount: Decodable, Hashable, Sendable {
    var name: String
    var sent: Int64
    var received: Int64
}

nonisolated struct Statistics: Decodable, Hashable, Sendable {
    var total = Amount()
    /// By date, such as `2026-12-29`.
    var days: [String: Amount] = [:]
    var devices: [String: DeviceAmount] = [:]
}

nonisolated struct Finding: Decodable, Hashable, Sendable {
    enum Level: String, Decodable, Sendable { case good, warning, problem }
    var level: Level
    var title: String
    var advice: String
}

nonisolated struct RemoteFile: Decodable, Hashable, Identifiable, Sendable {
    var id: String
    var name: String
    var size: Int64
    var mime: String
}

nonisolated struct Status: Decodable, Equatable, Sendable {
    enum Link: String, Decodable, Sendable { case share, receive }
    var port: Int
    var fingerprint: String
    var addresses: [String]
    var encryption: Bool
    var link: Link?
    var links: [String]
    var error: String?
    var portInUse: Bool
    var multicast: Bool
}

nonisolated enum TransferState: String, Decodable, Sendable {
    case queued, preparing, waiting, pin, pinInvalid, active, interrupted, finished, failed, declined, busy, cancelled, cancelledByPeer

    var ended: Bool {
        switch self {
        case .queued, .preparing, .waiting, .pin, .pinInvalid, .active, .interrupted: false
        default: true
        }
    }
}

nonisolated struct IncomingRequest: Decodable, Identifiable, Sendable {
    var id: String
    var device: Device
    var verified: Bool
    var files: [RemoteFile]
    var message: String?
    var folder: String
}

nonisolated struct DownloadRequest: Decodable, Hashable, Identifiable, Sendable {
    var id: String
    var host: String
    var browser: String?
}

nonisolated struct FileResult: Decodable, Sendable {
    enum State: String, Decodable, Sendable { case finished, failed }
    var id: String
    var file: String
    var state: State
    var path: String?
    var error: String?
}

nonisolated enum EngineEvent: Decodable, Sendable {
    case settings(SharedSettings)
    case knownDevices([KnownDevice])
    case history([HistoryEntry])
    case statistics(Statistics)
    case visibility(Visibility, NetworkName?)
    case status(Status)
    case devices([Device])
    case searching(Bool)
    case probed(host: String, found: Bool)
    case request(IncomingRequest)
    case requestEnded(id: String)
    case downloadRequest(DownloadRequest)
    case downloading(host: String, name: String)
    case transfer(id: String, incoming: Bool, device: Device, files: [RemoteFile])
    case state(id: String, state: TransferState, error: String?)
    case progress(id: String, bytes: Int64, speed: Int64)
    case fileState(FileResult)
    case convert(id: String, path: String)
    case pairing(code: String?)
    case paired(Device?, error: String?)
    case clipboard(Device, String)
    case backedUp(error: String?)
    case restored(AppSettings?, error: String?)
    case checked([Finding])
    case notice(String)

    private enum Key: String, CodingKey {
        case event, settings, devices, entries, statistics, visibility, network, active, host, id, name, incoming, device, files
        case state, error, bytes, speed, text, found, path, code, app, findings
    }

    init(from decoder: Decoder) throws {
        let values = try decoder.container(keyedBy: Key.self)
        func value<T: Decodable>(_ key: Key) throws -> T { try values.decode(T.self, forKey: key) }
        func optional<T: Decodable>(_ key: Key) throws -> T? { try values.decodeIfPresent(T.self, forKey: key) }
        let event: String = try value(.event)
        switch event {
        case "settings": self = .settings(try value(.settings))
        case "knownDevices": self = .knownDevices(try value(.devices))
        case "history": self = .history(try value(.entries))
        case "statistics": self = .statistics(try value(.statistics))
        case "visibility": self = .visibility(try value(.visibility), try optional(.network))
        case "status": self = .status(try Status(from: decoder))
        case "devices": self = .devices(try value(.devices))
        case "searching": self = .searching(try value(.active))
        case "probed": self = .probed(host: try value(.host), found: try value(.found))
        case "request": self = .request(try IncomingRequest(from: decoder))
        case "requestEnded": self = .requestEnded(id: try value(.id))
        case "downloadRequest": self = .downloadRequest(try DownloadRequest(from: decoder))
        case "downloading": self = .downloading(host: try value(.host), name: try value(.name))
        case "transfer": self = .transfer(id: try value(.id), incoming: try value(.incoming), device: try value(.device), files: try value(.files))
        case "state": self = .state(id: try value(.id), state: try value(.state), error: try optional(.error))
        case "progress": self = .progress(id: try value(.id), bytes: try value(.bytes), speed: try value(.speed))
        case "fileState": self = .fileState(try FileResult(from: decoder))
        case "convert": self = .convert(id: try value(.id), path: try value(.path))
        case "pairing": self = .pairing(code: try optional(.code))
        case "paired": self = .paired(try optional(.device), error: try optional(.error))
        case "clipboard": self = .clipboard(try value(.device), try value(.text))
        case "backedUp": self = .backedUp(error: try optional(.error))
        case "restored": self = .restored(try optional(.app), error: try optional(.error))
        case "checked": self = .checked(try value(.findings))
        case "notice": self = .notice(try value(.text))
        default: throw DecodingError.dataCorruptedError(forKey: .event, in: values, debugDescription: "Unknown event \(event)")
        }
    }
}

nonisolated struct Platform: Encodable, Equatable, Sendable {
    var name = "macOS"
    var computerName: String
    var dataFolder: String
    var downloads: String
    var language: String
    var utcOffset: Int
}

nonisolated enum EngineItem: Encodable, Sendable {
    case path(String), text(String)

    private enum Key: CodingKey { case path, text }
    func encode(to encoder: Encoder) throws {
        var values = encoder.container(keyedBy: Key.self)
        switch self {
        case let .path(path): try values.encode(path, forKey: .path)
        case let .text(text): try values.encode(text, forKey: .text)
        }
    }
}

/// The Rust engine that owns the network. Commands and events are JSON.
enum Engine {
    static func start() { _ = localsend_start(receive) }

    /// The first call loads the settings. Later ones report a new name of the Mac.
    static func start(_ platform: Platform) { send("start", ["platform": platform]) }
    static func settings(_ settings: SharedSettings) { send("settings", ["settings": settings]) }
    static func randomName() { send("randomName") }
    static func device(_ device: KnownDevice) { send("setDevice", ["device": device]) }
    static func network(_ network: NetworkName?) { send("network", ["network": network]) }
    static func restart() { send("restart") }
    static func refresh(scan: Bool) { send("refresh", ["scan": scan]) }
    static func probe(_ address: Address) { send("probe", ["address": address]) }
    /// `nil` declines.
    static func answer(_ id: String, files: [String]?) { send("answer", ["id": id, "files": files]) }
    static func answerDownload(_ id: String, accept: Bool) { send("answerDownload", ["id": id, "accept": accept]) }
    static func send(_ id: String, to device: Device, items: [EngineItem]) {
        send("send", ["id": id, "fingerprint": device.fingerprint, "items": items])
    }
    static func converted(_ id: String, path: String?) { send("converted", ["id": id, "path": path]) }
    static func showPairing(_ active: Bool) { send("showPairing", ["active": active]) }
    static func pair(_ code: String) { send("pair", ["code": code]) }
    static func clipboard(_ text: String) { send("clipboard", ["text": text]) }
    static func removeHistory(_ ids: Set<String>) { send("removeHistory", ["ids": ids.sorted()]) }
    static func clearHistory() { send("clearHistory") }
    static func resetStatistics() { send("resetStatistics") }
    static func backup(_ path: String, app: AppSettings) { send("backup", ["path": path, "app": app]) }
    static func restore(_ path: String) { send("restore", ["path": path]) }
    static func check(_ address: Address?) { send("check", ["address": address]) }
    static func pin(_ id: String, _ pin: String) { send("pin", ["id": id, "pin": pin]) }
    static func cancel(_ id: String) { send("cancel", ["id": id]) }
    static func share(_ items: [EngineItem], pin: String?, encryption: Bool) {
        send("shareLink", ["items": items, "pin": pin, "encryption": encryption])
    }
    static func receiveLink(encryption: Bool) { send("receiveLink", ["encryption": encryption]) }
    static func stopLink() { send("stopLink") }

    /// Release notes and other answers that do not need the running engine.
    nonisolated static func ask<T: Decodable>(_ question: [String: String]) -> T? {
        guard let data = try? JSONEncoder().encode(question) else { return nil }
        guard let answer = String(decoding: data, as: UTF8.self).withCString({ localsend_ask($0) }) else { return nil }
        defer { localsend_free(answer) }
        return try? JSONDecoder().decode(T.self, from: Data(bytes: answer, count: strlen(answer)))
    }

    private struct AnyValue: Encodable {
        let value: any Encodable
        func encode(to encoder: Encoder) throws { try value.encode(to: encoder) }
    }

    private static func send(_ command: String, _ values: [String: (any Encodable)?] = [:]) {
        var message = values.compactMapValues { $0.map(AnyValue.init) }
        message["command"] = AnyValue(value: command)
        guard let data = try? JSONEncoder().encode(message) else { return assertionFailure(command) }
        let accepted = String(decoding: data, as: UTF8.self).withCString { localsend_send($0) }
        assert(accepted, "The engine rejected \(command)")
    }
}

/// Runs on a thread of the engine. The main queue keeps the order of the events.
nonisolated private func receive(_ json: UnsafePointer<CChar>?) {
    guard let json else { return }
    let data = Data(bytes: json, count: strlen(json))
    do {
        let event = try JSONDecoder().decode(EngineEvent.self, from: data)
        DispatchQueue.main.async { AppModel.shared.handle(event) }
    } catch {
        NSLog("LocalSend could not read an engine event: \(error)")
    }
}
