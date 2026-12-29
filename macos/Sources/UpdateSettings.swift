import SwiftUI

struct UpdateSettings: View {
    @Environment(AppModel.self) private var model
    @State private var notes = false
    @State private var versions = false

    var body: some View {
        @Bindable var updates = model.updates
        Section {
            LabeledContent {
                if updates.found { Button(updates.button, action: updates.advance).buttonStyle(.borderedProminent).disabled(updates.restarts && !model.active.isEmpty) }
                else { Button(updates.button, action: updates.advance).disabled(updates.working) }
            } label: {
                Text("LocalSend \(VersionNote.current)")
                Text(updates.restarts && !model.active.isEmpty ? String(localized: "The update can be installed when the transfer is done.") : updates.status)
            }
            if updates.working {
                HStack {
                    ProgressView(value: updates.fraction).progressViewStyle(.linear)
                    if updates.cancellable { Button("Cancel", action: updates.cancel) }
                }
            }
        }
        Section {
            Toggle(isOn: Binding(get: { updates.automatic }, set: updates.setAutomatic)) {
                Text("Automatic updates")
                Text("Checks GitHub when LocalSend starts and downloads new versions. They are installed when you restart the app.")
            }.disabled(!updates.installs)
            Toggle(isOn: $updates.prereleases) {
                Text("Prereleases")
                Text("Get early versions. They can be less stable.")
            }.disabled(updates.working)
        }
        Section {
            LabeledContent("Release notes") { Button("View…") { notes = true } }
            LabeledContent("Earlier versions") { Button("View…") { versions = true } }
            LabeledContent("Source code and issues") { Link("GitHub", destination: MacRelease.page.deletingLastPathComponent()) }
        }
        .sheet(isPresented: $notes) { ReleaseNotes(update: updates.note) }
        .sheet(isPresented: $versions) { EarlierVersions() }
    }
}

private struct ReleaseNotes: View {
    @Environment(\.dismiss) private var dismiss
    @State private var selection: String
    private let update: VersionNote?
    private let notes: [VersionNote]

    init(update: VersionNote?) {
        var notes = VersionNote.history()
        if !notes.contains(where: { $0.version == VersionNote.current }) { notes.insert(VersionNote(version: VersionNote.current, markdown: ""), at: 0) }
        if let update { notes = [update] + notes.filter { $0.version != update.version } }
        self.update = update
        self.notes = notes
        _selection = State(initialValue: notes[0].version)
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 14) {
            Text("Release Notes").font(.title2.bold())
            Picker("Version", selection: $selection) {
                ForEach(notes) { note in
                    Text(note.version + (note.version == VersionNote.current ? " (" + String(localized: "installed") + ")" : note.version == update?.version ? " (" + String(localized: "available") + ")" : "")).tag(note.version)
                }
            }
            NoteText(markdown: notes.first { $0.version == selection }?.markdown ?? "").id(selection)
            HStack { Spacer(); Button("Done") { dismiss() }.keyboardShortcut(.defaultAction) }
        }.padding(22).frame(width: 520, height: 430)
    }
}

/// The sandbox and Sparkle do not allow the app to install an older version, so this leads to its download.
private struct EarlierVersions: View {
    @Environment(\.dismiss) private var dismiss
    @Environment(AppModel.self) private var model
    @State private var releases: [MacRelease]?
    @State private var selection: String?
    @State private var message = String(localized: "There are no earlier versions on GitHub.")

    var body: some View {
        VStack(alignment: .leading, spacing: 14) {
            Text("Earlier Versions").font(.title2.bold())
            if let releases, let release = releases.first(where: { $0.id == selection }) {
                Picker("Version", selection: $selection) {
                    ForEach(releases) { release in
                        Text([release.build ?? release.id, release.prerelease ? String(localized: "Prerelease") : nil, release.published_at.map { String($0.prefix(10)) }].compactMap(\.self).joined(separator: " · "))
                            .tag(Optional(release.id))
                    }
                }
                NoteText(markdown: release.body ?? "").id(release.id)
                Text("To go back, download this version and replace LocalSend in Applications. Turn off automatic updates to stay on it.")
                    .font(.callout).foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true)
            } else if releases == nil {
                ProgressView().frame(maxWidth: .infinity, maxHeight: .infinity)
            } else {
                Text(message).foregroundStyle(.secondary).frame(maxWidth: .infinity, maxHeight: .infinity)
            }
            HStack {
                Spacer()
                Button("Close") { dismiss() }.keyboardShortcut(.cancelAction)
                if let release = releases?.first(where: { $0.id == selection }) { Link("Open on GitHub", destination: release.link).buttonStyle(.borderedProminent) }
            }
        }
        .padding(22).frame(width: 520, height: 430)
        .task {
            do { releases = try await MacRelease.list(prereleases: model.updates.prereleases).filter { MacRelease.older($0.build!, MacRelease.current) } }
            catch { message = error.localizedDescription; releases = [] }
            selection = releases?.first?.id
        }
    }
}

/// The Markdown of release notes: headings, lists, quotes and code.
private struct NoteText: View {
    let markdown: String

    var body: some View {
        ScrollView {
            VStack(alignment: .leading, spacing: 6) {
                if markdown.isEmpty { Text("There are no release notes for this version.").foregroundStyle(.secondary) }
                ForEach(Array(lines.enumerated()), id: \.offset) { _, line in
                    if line.code { Text(line.text.isEmpty ? " " : line.text).monospaced() } else { row(line.text) }
                }
            }.frame(maxWidth: .infinity, alignment: .leading).textSelection(.enabled)
        }.frame(maxHeight: .infinity)
    }

    private var lines: [(text: String, code: Bool)] {
        var code = false
        return markdown.components(separatedBy: .newlines).compactMap { line in
            if line.trimmingCharacters(in: .whitespaces).hasPrefix("```") { code.toggle(); return nil }
            return (line, code)
        }
    }

    @ViewBuilder private func row(_ line: String) -> some View {
        if line.hasPrefix("#") { Text(inline(String(line.drop { $0 == "#" || $0 == " " }))).font(.headline).padding(.top, 5) }
        else if line.hasPrefix("- ") || line.hasPrefix("* ") {
            HStack(alignment: .firstTextBaseline, spacing: 6) { Text("•"); Text(inline(String(line.dropFirst(2)))) }
        }
        else if line.hasPrefix("> ") { Text(inline(String(line.dropFirst(2)))).italic().foregroundStyle(.secondary).padding(.leading, 10) }
        else if !line.isEmpty { Text(inline(line)) }
    }

    /// Keeps the text of links, without their destination.
    private func inline(_ line: String) -> AttributedString {
        let text = line.replacing(/!?\[([^\]]*)\]\([^)]*\)/) { String($0.1) }
        var result = (try? AttributedString(markdown: text, options: .init(interpretedSyntax: .inlineOnlyPreservingWhitespace))) ?? AttributedString(text)
        result.link = nil
        return result
    }
}
