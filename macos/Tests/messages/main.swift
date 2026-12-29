import Foundation

/// Stands in for the model of the app.
final class AppModel {
    static let shared = AppModel()
    func handle(_ event: EngineEvent) {}
}

/// The bridge passes the settings of the app along without reading them.
struct AppSettings: Codable, Equatable {}

let messages = try JSONSerialization.jsonObject(with: Data(contentsOf: URL(filePath: CommandLine.arguments[1]))) as! [String: [[String: Any]]]
let source = try String(contentsOfFile: CommandLine.arguments[2], encoding: .utf8)
var failed = false

for event in messages["events"]! {
    do { _ = try JSONDecoder().decode(EngineEvent.self, from: JSONSerialization.data(withJSONObject: event)) }
    catch { failed = true; print("Event \(event["event"] ?? "?"): \(error)") }
}
// `ask` has its own names. All others are commands of the bridge.
let known = Set(messages["commands"]!.compactMap { $0["command"] as? String })
let used = Set(source.matches(of: /[^a-z]send\("([a-zA-Z]+)"/).map { String($0.1) })
for command in used.subtracting(known).sorted() { failed = true; print("The bridge does not know the command \(command).") }
for command in known.subtracting(used).sorted() { failed = true; print("The app does not use the command \(command).") }

print(failed ? "Failed." : "All \(messages["events"]!.count) events and \(known.count) commands match.")
exit(failed ? 1 : 0)
