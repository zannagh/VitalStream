import SwiftUI
import VitalStreamKit

/// The last background wakes: when, what woke the app, and how each ended. Times, counts and labels only.
struct WakeLogSection: View {
    let log: WakeLog
    @State private var showsAll = false

    private static let shown = 10

    var body: some View {
        Section {
            if log.entries.isEmpty {
                Text("No background wake yet.").foregroundStyle(.secondary)
            }
            ForEach(showsAll ? log.entries : Array(log.entries.prefix(Self.shown))) { entry in
                row(entry)
            }
            if log.entries.count > Self.shown {
                Button(showsAll ? "Show fewer" : "Show all \(log.entries.count)") { showsAll.toggle() }
            }
            if !log.refusedDelivery.isEmpty {
                Label(
                    "iOS refused Health updates in the background for \(log.refusedDelivery.count) types. They sync when the app runs.",
                    systemImage: "exclamationmark.triangle"
                )
                .font(.footnote)
            }
        } header: {
            Label("Background wakes", systemImage: "moon.zzz")
        } footer: {
            Text("A wake answers the Health updates that arrive with it. \"Not finished\" means iOS ended the app before the wake was done.")
        }
    }

    private func row(_ entry: WakeLogEntry) -> some View {
        VStack(alignment: .leading, spacing: 2) {
            HStack {
                Text(entry.trigger.label)
                Spacer()
                Text(entry.outcome?.text ?? "Not finished")
                    .foregroundStyle(entry.outcome.map(Self.isGood) ?? false ? Color.secondary : Color.orange)
            }
            HStack {
                Text(entry.date, format: .dateTime.day().month().hour().minute().second())
                if entry.wakes > 1 {
                    Text("· \(entry.wakes) updates")
                }
            }
            .font(.caption)
            .foregroundStyle(.secondary)
        }
    }

    private static func isGood(_ outcome: WakeOutcome) -> Bool {
        if case .uploaded = outcome {
            return true
        }
        return false
    }
}
