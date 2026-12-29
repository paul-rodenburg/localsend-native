import CoreImage.CIFilterBuiltins
import SwiftUI

/// Exchanges files with devices that only have a browser.
struct LinkView: View {
    @Environment(AppModel.self) private var model
    @State private var kind = Status.Link.share
    @State private var encryption = false
    @State private var requirePIN = false
    @State private var pin = String(format: "%06d", Int.random(in: 0...999_999))
    @State private var accepted = Set<String>()

    var body: some View {
        Group {
            if let status = model.status, let link = status.link { active(status, link) } else { setup }
        }
        .formStyle(.grouped).frame(maxWidth: 700).frame(maxWidth: .infinity)
        .navigationTitle("Browser Link").navigationSubtitle("")
    }

    private var setup: some View {
        Form {
            Section {
                VStack(spacing: 10) {
                    Image(systemName: "link.circle.fill").font(.system(size: 52)).symbolRenderingMode(.hierarchical).foregroundStyle(.tint).accessibilityHidden(true)
                    Text("Exchange files without the app").font(.title2.bold())
                    Text("Open a link or scan a code on the other device. Any browser on this network works.").foregroundStyle(.secondary).multilineTextAlignment(.center)
                }.frame(maxWidth: .infinity).padding(.vertical, 12)
            }
            Section {
                Picker("Direction", selection: $kind) {
                    Text("Share files").tag(Status.Link.share)
                    Text("Receive files").tag(Status.Link.receive)
                }.pickerStyle(.segmented)
                if kind == .share {
                    LabeledContent {
                        Button(model.selection.isEmpty ? "Choose Files…" : "Add More…") { model.chooseFiles(); model.page = .link }
                    } label: {
                        Text("Files")
                        Text(model.selection.isEmpty ? String(localized: "Nothing selected") : model.selection.map(\.name).formatted(.list(type: .and))).lineLimit(2)
                    }
                    Toggle(isOn: $requirePIN) { Text("Require a PIN"); Text("Visitors enter it before they see the files.") }
                    if requirePIN { TextField("PIN", text: $pin).monospacedDigit() }
                }
                Toggle(isOn: $encryption) {
                    Text("Encrypt the connection")
                    Text(encryption ? "Browsers warn about the certificate, because this Mac made it itself." : "Others on this network could read the files. Turn this on when you don't trust it.")
                }
            }
            Section {
                Button(kind == .share ? "Start Sharing" : "Start Receiving", systemImage: "play.fill") { start() }
                    .buttonStyle(.glassProminent).controlSize(.large).frame(maxWidth: .infinity)
                    .disabled(kind == .share && (model.selection.isEmpty || requirePIN && pin.isEmpty) || !model.active.isEmpty || model.status?.error != nil)
            }.listRowBackground(Color.clear)
        }
    }

    private func start() {
        if kind == .share { Engine.share(model.selection.map(\.engineItem), pin: requirePIN ? pin : nil, encryption: encryption) }
        else { Engine.receiveLink(encryption: encryption) }
    }

    private func active(_ status: Status, _ link: Status.Link) -> some View {
        Form {
            Section {
                VStack(spacing: 14) {
                    if let url = status.links.first {
                        QRCode(text: url).frame(width: 190, height: 190).padding(14).background(.white, in: .rect(cornerRadius: 20))
                        Text(url).font(.title3.monospaced()).textSelection(.enabled)
                    } else { ContentUnavailableView("No network", systemImage: "wifi.slash") }
                    Text(link == .share ? "Scan the code or open the address to download the files." : "Scan the code or open the address to send files to this Mac.")
                        .foregroundStyle(.secondary)
                    HStack {
                        if let url = status.links.first { Button("Copy Link", systemImage: "document.on.document") { copyToPasteboard(url) }.buttonStyle(.glass) }
                        Button("Stop", systemImage: "stop.fill") { Engine.stopLink() }.buttonStyle(.glassProminent)
                    }.controlSize(.large)
                }.frame(maxWidth: .infinity).padding(.vertical, 12)
            }
            let waiting = model.downloadRequests.filter { !accepted.contains($0.id) }
            if !waiting.isEmpty {
                Section("Waiting for your approval") {
                    ForEach(waiting) { request in
                        LabeledContent {
                            Button("Decline") { answer(request, false) }
                            Button("Allow") { answer(request, true) }.buttonStyle(.borderedProminent)
                        } label: { Text(request.host); Text(browserName(request.browser)) }
                    }
                }
            }
            if status.links.count > 1 {
                Section("Other addresses") {
                    ForEach(status.links.dropFirst(), id: \.self) { Text($0).monospaced().textSelection(.enabled) }
                }
            }
            if !model.downloads.isEmpty {
                Section("Downloads") { ForEach(Array(model.downloads.enumerated()), id: \.offset) { Text($1).lineLimit(1).truncationMode(.middle) } }
            }
        }
    }

    private func answer(_ request: DownloadRequest, _ accept: Bool) {
        Engine.answerDownload(request.id, accept: accept)
        model.downloadRequests.removeAll { $0.id == request.id }
    }

    /// A short name from the user agent. The order matters, because browsers imitate each other.
    private func browserName(_ agent: String?) -> String {
        guard let agent else { return String(localized: "Unknown browser") }
        let browser = [("Edg", "Edge"), ("Firefox", "Firefox"), ("FxiOS", "Firefox"), ("CriOS", "Chrome"), ("Chrome", "Chrome"), ("Safari", "Safari")].first { agent.contains($0.0) }?.1
        let system = [("iPhone", "iPhone"), ("iPad", "iPad"), ("Android", "Android"), ("Windows", "Windows"), ("Mac OS", "Mac"), ("Linux", "Linux")].first { agent.contains($0.0) }?.1
        return browser.map { name in system.map { String(localized: "\(name) on \($0)") } ?? name } ?? agent
    }
}

struct QRCode: View {
    let text: String

    var body: some View {
        if let image { Image(nsImage: image).interpolation(.none).resizable().scaledToFit().accessibilityLabel("QR code for \(text)") }
    }

    private var image: NSImage? {
        let filter = CIFilter.qrCodeGenerator()
        filter.message = Data(text.utf8)
        guard let output = filter.outputImage else { return nil }
        let representation = NSCIImageRep(ciImage: output)
        let image = NSImage(size: representation.size)
        image.addRepresentation(representation)
        return image
    }
}
