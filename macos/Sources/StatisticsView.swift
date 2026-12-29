import Charts
import SwiftUI

struct StatisticsView: View {
    @Environment(AppModel.self) private var model
    @State private var days = 30
    @State private var resetting = false

    private struct Day: Identifiable {
        let date: Date
        let incoming: Bool
        let bytes: Int64
        var id: String { "\(date.timeIntervalSince1970) \(incoming)" }
    }

    var body: some View {
        let total = model.statistics.total
        ScrollView {
            VStack(alignment: .leading, spacing: 22) {
                LazyVGrid(columns: [GridItem(.adaptive(minimum: 220), spacing: 12)], spacing: 12) {
                    tile("Received", "arrow.down.circle.fill", total.received, total.receivedFiles)
                    tile("Sent", "arrow.up.circle.fill", total.sent, total.sentFiles)
                }
                VStack(alignment: .leading, spacing: 12) {
                    HStack {
                        Text("Per day").font(.title3.bold())
                        Spacer()
                        Picker("Period", selection: $days) {
                            Text("7 days").tag(7)
                            Text("30 days").tag(30)
                            Text("1 year").tag(365)
                        }.pickerStyle(.segmented).labelsHidden().fixedSize()
                    }
                    chart
                }
                .padding(16).background(.quinary, in: .rect(cornerRadius: 16))
                if !model.statistics.devices.isEmpty { devices }
            }
            .padding(20).frame(maxWidth: 860).frame(maxWidth: .infinity)
        }
        .overlay {
            if total.sentFiles + total.receivedFiles == 0 {
                ContentUnavailableView("Nothing here yet", systemImage: "chart.bar", description: Text("Your transfers are counted on this Mac only."))
                    .background(.background)
            }
        }
        .navigationTitle("Statistics").navigationSubtitle("")
        .toolbar { Button("Reset Statistics", systemImage: "arrow.counterclockwise") { resetting = true }.disabled(model.statistics == Statistics()).help("Reset the statistics") }
        .confirmationDialog("Reset the statistics?", isPresented: $resetting) {
            Button("Reset", role: .destructive) { Engine.resetStatistics() }
        } message: { Text("The history stays as it is.") }
    }

    private func tile(_ title: LocalizedStringKey, _ icon: String, _ size: Int64, _ files: Int64) -> some View {
        HStack(spacing: 14) {
            Image(systemName: icon).font(.largeTitle).foregroundStyle(.tint).accessibilityHidden(true)
            VStack(alignment: .leading, spacing: 2) {
                Text(title).foregroundStyle(.secondary)
                Text(bytes(size)).font(.title.bold()).monospacedDigit()
                Text(fileCount(Int(files))).font(.callout).foregroundStyle(.secondary)
            }
            Spacer(minLength: 0)
        }
        .padding(16).background(.quinary, in: .rect(cornerRadius: 16)).accessibilityElement(children: .combine)
    }

    private var chart: some View {
        let received = String(localized: "Received"), sent = String(localized: "Sent")
        return Chart(values) { day in
            BarMark(x: .value("Date", day.date, unit: days > 31 ? .month : .day), y: .value("Size", day.bytes))
                .foregroundStyle(by: .value("Direction", day.incoming ? received : sent))
                .position(by: .value("Direction", day.incoming ? received : sent))
        }
        .chartXScale(domain: first...Calendar.current.date(byAdding: .day, value: 1, to: Calendar.current.startOfDay(for: .now))!)
        .chartForegroundStyleScale([received: Color.accentColor, sent: Color.orange])
        .chartYAxis { AxisMarks { value in AxisGridLine(); AxisValueLabel { if let size = value.as(Int64.self) { Text(bytes(size)) } } } }
        .frame(height: 220)
    }

    private var first: Date { Calendar.current.date(byAdding: .day, value: 1 - days, to: Calendar.current.startOfDay(for: .now))! }

    private var values: [Day] {
        model.statistics.days.flatMap { name, amount -> [Day] in
            let parts = name.split(separator: "-").compactMap { Int($0) }
            guard parts.count == 3, let date = Calendar(identifier: .gregorian).date(from: DateComponents(year: parts[0], month: parts[1], day: parts[2])), date >= first else { return [] }
            return [Day(date: date, incoming: true, bytes: amount.received), Day(date: date, incoming: false, bytes: amount.sent)]
        }
    }

    private var devices: some View {
        let list = model.statistics.devices.sorted { $0.value.sent + $0.value.received > $1.value.sent + $1.value.received }.prefix(10)
        let most = max(1, list.first.map { $0.value.sent + $0.value.received } ?? 1)
        return VStack(alignment: .leading, spacing: 12) {
            Text("Per device").font(.title3.bold())
            ForEach(list, id: \.key) { fingerprint, amount in
                VStack(alignment: .leading, spacing: 4) {
                    HStack {
                        Text(model.preferences.known(fingerprint)?.name ?? amount.name).lineLimit(1)
                        Spacer()
                        Text("↓ \(bytes(amount.received))  ↑ \(bytes(amount.sent))").foregroundStyle(.secondary).monospacedDigit()
                    }
                    ProgressView(value: Double(amount.sent + amount.received) / Double(most)).progressViewStyle(.linear).accessibilityHidden(true)
                }
            }
        }
        .padding(16).background(.quinary, in: .rect(cornerRadius: 16))
    }
}
