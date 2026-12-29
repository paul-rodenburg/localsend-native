import SwiftUI

struct DialogView: View {
    let dialog: Dialog

    var body: some View {
        switch dialog {
        case let .request(request): RequestDialog(request: request)
        case let .message(request): MessageDialog(request: request)
        case let .pin(transfer): PINDialog(transfer: transfer)
        case let .compose(device): ComposeDialog(device: device)
        case .address: AddressDialog()
        case let .pair(code): PairDialog(code: code ?? "")
        case let .device(device): DeviceEditor(device: device) { AppModel.shared.dismissDialog() }
        case .check: CheckDialog()
        }
    }
}

private struct RequestDialog: View {
    @Environment(AppModel.self) private var model
    @Environment(Preferences.self) private var preferences
    let request: IncomingRequest
    @State private var declined = Set<String>()
    @State private var favorite = false

    private var accepted: [RemoteFile] { request.files.filter { !declined.contains($0.id) } }

    var body: some View {
        VStack(spacing: 16) {
            DeviceIcon(device: request.device, size: 64)
            VStack(spacing: 4) {
                Text(request.device.name).font(.title2.bold()).lineLimit(2).multilineTextAlignment(.center)
                Text(request.files.count == 1 ? String(localized: "wants to send you a file") : String(localized: "wants to send you \(request.files.count) files")).foregroundStyle(.secondary)
                Text(request.device.details).font(.callout).foregroundStyle(.tertiary)
            }
            if !request.verified {
                Label("This connection is not encrypted, so the sender's identity is not confirmed.", systemImage: "exclamationmark.shield")
                    .font(.callout).foregroundStyle(.orange).fixedSize(horizontal: false, vertical: true)
            }
            List(request.files) { file in
                Toggle(isOn: Binding(get: { !declined.contains(file.id) }, set: { if $0 { declined.remove(file.id) } else { declined.insert(file.id) } })) {
                    HStack(spacing: 10) {
                        FileIcon(url: nil, name: file.name, size: 22)
                        Text(file.name).lineLimit(1).truncationMode(.middle)
                        Spacer(minLength: 8)
                        Text(bytes(file.size)).foregroundStyle(.secondary).monospacedDigit()
                    }
                }
            }
            .frame(height: min(220, CGFloat(request.files.count) * 32 + 24)).scrollContentBackground(.hidden)
            .background(.quinary, in: .rect(cornerRadius: 14))
            HStack {
                Text("Save to \((request.folder as NSString).lastPathComponent)").help(request.folder)
                Spacer()
                Text("\(accepted.count) of \(request.files.count) · \(bytes(accepted.reduce(0) { $0 + $1.size }))").monospacedDigit()
            }.font(.callout).foregroundStyle(.secondary)
            if request.verified, !request.device.favorite {
                Toggle("Add \(request.device.name) to favorites", isOn: $favorite).frame(maxWidth: .infinity, alignment: .leading)
            }
            HStack {
                if !request.device.fingerprint.isEmpty {
                    Menu("More") {
                        Button("Decline and Block", systemImage: "hand.raised", role: .destructive) {
                            preferences.change(request.device) { $0.blocked = true }
                            model.answer(request, files: nil)
                        }
                    }.menuStyle(.button).labelStyle(.iconOnly).fixedSize()
                }
                Button("Decline", role: .cancel) { model.answer(request, files: nil) }.keyboardShortcut(.cancelAction).frame(maxWidth: .infinity)
                Button("Accept") {
                    if favorite { preferences.toggleFavorite(request.device) }
                    model.answer(request, files: accepted.map(\.id))
                }.keyboardShortcut(.defaultAction).disabled(accepted.isEmpty).frame(maxWidth: .infinity)
            }.controlSize(.large).buttonSizing(.flexible)
        }
        .padding(24).frame(width: 440)
    }
}

private struct MessageDialog: View {
    @Environment(AppModel.self) private var model
    let request: IncomingRequest

    var body: some View {
        let message = request.message ?? ""
        let link = URL(string: message.trimmingCharacters(in: .whitespacesAndNewlines)).flatMap { ["http", "https"].contains($0.scheme?.lowercased()) && $0.host() != nil ? $0 : nil }
        VStack(spacing: 16) {
            DeviceIcon(device: request.device, size: 64)
            VStack(spacing: 4) {
                Text(request.device.name).font(.title2.bold()).lineLimit(2)
                Text(link == nil ? "sent you a message" : "sent you a link").foregroundStyle(.secondary)
            }
            ScrollView {
                Text(linked(message)).textSelection(.enabled).frame(maxWidth: .infinity, alignment: .leading).padding(14)
            }
            .frame(maxHeight: 260).fixedSize(horizontal: false, vertical: message.count < 600).background(.quinary, in: .rect(cornerRadius: 14))
            HStack {
                Button("Close", role: .cancel) { model.dismissDialog() }.keyboardShortcut(.cancelAction)
                if let link { Button("Open Link") { NSWorkspace.shared.open(link); model.dismissDialog() } }
                Button("Copy") { copyToPasteboard(message); model.dismissDialog() }.keyboardShortcut(.defaultAction)
            }.controlSize(.large).buttonSizing(.flexible)
        }
        .padding(24).frame(width: 440)
    }

    /// The message with its web links made clickable.
    private func linked(_ message: String) -> AttributedString {
        let text = NSMutableAttributedString(string: message)
        let detector = try? NSDataDetector(types: NSTextCheckingResult.CheckingType.link.rawValue)
        detector?.enumerateMatches(in: message, range: NSRange(location: 0, length: text.length)) { match, _, _ in
            if let match, let url = match.url, ["http", "https"].contains(url.scheme?.lowercased()) { text.addAttribute(.link, value: url, range: match.range) }
        }
        return AttributedString(text)
    }
}

private struct PINDialog: View {
    @Environment(AppModel.self) private var model
    let transfer: Transfer
    @State private var pin = ""

    var body: some View {
        Form {
            TextField("PIN", text: $pin).onSubmit(submit)
            if transfer.state == .pinInvalid { Label("That PIN is not correct.", systemImage: "xmark.circle.fill").foregroundStyle(.red) }
        }
        .formStyle(.grouped).scrollDisabled(true)
        .dialog(String(localized: "Enter the PIN of \(transfer.device.name)"), confirm: String(localized: "Send"), enabled: !pin.isEmpty, action: submit)
    }

    private func submit() {
        guard !pin.isEmpty else { return }
        // The next answer of the device opens the dialog again.
        model.dialogs.removeAll { $0.id == "pin" + transfer.id }
        Engine.pin(transfer.id, pin)
    }
}

private struct ComposeDialog: View {
    @Environment(AppModel.self) private var model
    let device: Device?
    @State private var text = ""
    @FocusState private var focused: Bool

    var body: some View {
        TextEditor(text: $text).font(.body).focused($focused).scrollContentBackground(.hidden)
            .padding(10).frame(height: 170).background(.quinary, in: .rect(cornerRadius: 14)).padding(.horizontal, 20).padding(.vertical, 4)
            .onAppear { focused = true }
            .dialog(device.map { String(localized: "Message to \($0.name)") } ?? String(localized: "New message"), confirm: device == nil ? String(localized: "Add") : String(localized: "Send"),
                    enabled: !text.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty) {
                model.dismissDialog()
                if let device { model.send([SendItem(content: .text(text), size: Int64(text.utf8.count))], to: [device]) } else { model.add(text: text) }
            }
    }
}

private struct AddressDialog: View {
    @Environment(AppModel.self) private var model
    @State private var address = ""

    var body: some View {
        Form {
            TextField("IP address", text: $address, prompt: Text("192.168.1.20")).onSubmit { model.probe(address) }
            if model.probing { ProgressView("Looking for the device…").controlSize(.small) }
            if let host = model.unanswered { Label("No device answered at \(host).", systemImage: "xmark.circle.fill").foregroundStyle(.red) }
        }
        .formStyle(.grouped).scrollDisabled(true)
        .dialog(String(localized: "Connect to an address"), confirm: String(localized: "Connect"), enabled: !address.isEmpty && !model.probing) { model.probe(address) }
    }
}

extension View {
    /// A title above and the two buttons below.
    func dialog(_ title: String, confirm: String, enabled: Bool, action: @escaping () -> Void) -> some View {
        VStack(spacing: 8) {
            Text(title).font(.headline).padding(.top, 20)
            self
            HStack {
                Button("Cancel", role: .cancel) { AppModel.shared.dismissDialog() }.keyboardShortcut(.cancelAction)
                Button(confirm, action: action).keyboardShortcut(.defaultAction).disabled(!enabled)
            }.controlSize(.large).buttonSizing(.flexible).padding([.horizontal, .bottom], 20)
        }.frame(width: 400).fixedSize(horizontal: false, vertical: true)
    }
}
