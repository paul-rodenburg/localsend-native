@preconcurrency import AVFoundation
import SwiftUI

/// Shows the code of this Mac, or takes the one of another device.
struct PairDialog: View {
    @Environment(AppModel.self) private var model
    @State var code: String
    @State private var entering = false
    @State private var scanning = false
    @State private var working = false

    var body: some View {
        VStack(spacing: 16) {
            VStack(spacing: 4) {
                Text("Pair your devices").font(.title2.bold())
                Text("Paired devices are favorites that prove who they are. They can also share the clipboard.")
                    .foregroundStyle(.secondary).multilineTextAlignment(.center).fixedSize(horizontal: false, vertical: true)
            }
            Picker("Method", selection: $entering) {
                Text("Show a Code").tag(false)
                Text("Use a Code").tag(true)
            }.pickerStyle(.segmented).labelsHidden()
            if entering { enter } else { show }
            if let error = model.pairingError { Label(error, systemImage: "exclamationmark.triangle.fill").foregroundStyle(.orange).fixedSize(horizontal: false, vertical: true) }
            HStack {
                Button("Cancel", role: .cancel) { model.dismissDialog() }.keyboardShortcut(.cancelAction)
                if entering { Button("Pair", action: pair).keyboardShortcut(.defaultAction).disabled(code.isEmpty || working) }
            }.controlSize(.large).buttonSizing(.flexible)
        }
        .padding(24).frame(width: 440)
        .onAppear { entering = !code.isEmpty; if !entering { Engine.showPairing(true) } }
        .onChange(of: entering) { model.pairingError = nil; scanning = false; Engine.showPairing(!entering) }
        .onChange(of: model.pairingError) { working = false }
    }

    @ViewBuilder private var show: some View {
        if let code = model.pairingCode {
            QRCode(text: code).frame(width: 210, height: 210).padding(12).background(.white, in: .rect(cornerRadius: 18))
            Text("On the other Mac or PC, choose Pair a Device and scan this code. It works once and for five minutes.")
                .font(.callout).foregroundStyle(.secondary).multilineTextAlignment(.center)
            Button("Copy Code", systemImage: "document.on.document") { copyToPasteboard(code) }
        } else if model.pairingError == nil {
            Button("Show a New Code", systemImage: "arrow.clockwise") { Engine.showPairing(true) }.frame(height: 210)
        }
    }

    @ViewBuilder private var enter: some View {
        if scanning {
            CodeScanner { text in
                code = text
                scanning = false
                pair()
            }
            .frame(height: 230).clipShape(.rect(cornerRadius: 18))
        } else {
            Button("Scan with the Camera", systemImage: "camera", action: scan).controlSize(.large)
        }
        TextField("Code", text: $code, prompt: Text("Or paste the code here")).textFieldStyle(.roundedBorder).onSubmit(pair)
        Text("Only pair with a device that you can see.").font(.callout).foregroundStyle(.secondary)
        if working { ProgressView().controlSize(.small) }
    }

    private func pair() {
        guard !code.isEmpty else { return }
        model.pairingError = nil
        working = true
        Engine.pair(code)
    }

    private func scan() {
        Task {
            if await AVCaptureDevice.requestAccess(for: .video), AVCaptureDevice.default(for: .video) != nil { scanning = true }
            else { model.pairingError = String(localized: "No camera is available. Allow it in System Settings > Privacy & Security > Camera, or paste the code.") }
        }
    }
}

private struct CodeScanner: NSViewRepresentable {
    let found: (String) -> Void

    func makeCoordinator() -> Coordinator { Coordinator(found) }

    func makeNSView(context: Context) -> NSView {
        let view = NSView()
        view.wantsLayer = true
        let layer = AVCaptureVideoPreviewLayer(session: context.coordinator.start())
        layer.videoGravity = .resizeAspectFill
        layer.autoresizingMask = [.layerWidthSizable, .layerHeightSizable]
        view.layer = layer
        return view
    }

    func updateNSView(_ view: NSView, context: Context) {}
    static func dismantleNSView(_ view: NSView, coordinator: Coordinator) { coordinator.stop() }

    final class Coordinator: NSObject, AVCaptureMetadataOutputObjectsDelegate {
        // The session is thread-safe, and starting it takes too long for the main thread.
        private nonisolated(unsafe) let session = AVCaptureSession()
        private let found: (String) -> Void

        init(_ found: @escaping (String) -> Void) { self.found = found }

        func start() -> AVCaptureSession {
            let output = AVCaptureMetadataOutput()
            if let camera = AVCaptureDevice.default(for: .video), let input = try? AVCaptureDeviceInput(device: camera), session.canAddInput(input), session.canAddOutput(output) {
                session.addInput(input)
                session.addOutput(output)
                output.setMetadataObjectsDelegate(self, queue: .main)
                if output.availableMetadataObjectTypes.contains(.qr) { output.metadataObjectTypes = [.qr] }
            }
            DispatchQueue.global().async { [session] in session.startRunning() }
            return session
        }

        func stop() { DispatchQueue.global().async { [session] in session.stopRunning() } }

        nonisolated func metadataOutput(_ output: AVCaptureMetadataOutput, didOutput objects: [AVMetadataObject], from connection: AVCaptureConnection) {
            guard let text = objects.lazy.compactMap({ ($0 as? AVMetadataMachineReadableCodeObject)?.stringValue }).first(where: { $0.hasPrefix("localsend-native://pair") }) else { return }
            MainActor.assumeIsolated {
                stop()
                found(text)
            }
        }
    }
}

/// Finds out why devices do not see each other.
struct CheckDialog: View {
    @Environment(AppModel.self) private var model
    @State private var address = ""

    var body: some View {
        VStack(spacing: 16) {
            VStack(spacing: 4) {
                Text("Check the connection").font(.title2.bold())
                Text("Enter the address of a device that is missing, or leave it empty.").foregroundStyle(.secondary).multilineTextAlignment(.center)
            }
            HStack {
                TextField("Address", text: $address, prompt: Text("192.168.1.20")).textFieldStyle(.roundedBorder).onSubmit(check)
                Button("Check", action: check)
            }
            if let findings = model.findings {
                ScrollView {
                    VStack(alignment: .leading, spacing: 12) { ForEach(findings, id: \.self, content: row) }.frame(maxWidth: .infinity, alignment: .leading).padding(14)
                }
                .frame(maxHeight: 320).fixedSize(horizontal: false, vertical: findings.count < 5).background(.quinary, in: .rect(cornerRadius: 14))
            } else { ProgressView().frame(height: 80) }
            Button("Done") { model.dismissDialog() }.keyboardShortcut(.cancelAction).controlSize(.large).buttonSizing(.flexible)
        }
        .padding(24).frame(width: 460).onAppear(perform: check)
    }

    private func check() {
        model.findings = nil
        Engine.check(Address(typed: address))
    }

    private func row(_ finding: Finding) -> some View {
        HStack(alignment: .firstTextBaseline, spacing: 10) {
            switch finding.level {
            case .good: Image(systemName: "checkmark.circle.fill").foregroundStyle(.green).accessibilityLabel("Good")
            case .warning: Image(systemName: "exclamationmark.triangle.fill").foregroundStyle(.orange).accessibilityLabel("Warning")
            case .problem: Image(systemName: "xmark.octagon.fill").foregroundStyle(.red).accessibilityLabel("Problem")
            }
            VStack(alignment: .leading, spacing: 2) {
                Text(finding.title)
                if !finding.advice.isEmpty { Text(finding.advice).font(.callout).foregroundStyle(.secondary) }
            }.textSelection(.enabled)
        }
    }
}
