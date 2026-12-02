import SwiftUI
import VitalStreamKit

/// What each type last sent, and the way to the diagnostics.
struct SyncSections: View {
    private var coordinator: SyncCoordinator {
        AppServices.shared.coordinator
    }

    var body: some View {
        lastSeen
        Section {
            NavigationLink {
                SyncDiagnosticsView()
            } label: {
                Label("Sync diagnostics", systemImage: "stethoscope")
            }
        }
    }

    @ViewBuilder
    private var lastSeen: some View {
        if !coordinator.lastSeen.isEmpty {
            Section {
                ForEach(coordinator.lastSeen.keys.sorted(), id: \.self) { type in
                    if let date = coordinator.lastSeen[type] {
                        lastSeenRow(shortName(type), date)
                    }
                }
            } header: {
                Label("Last received from Health", systemImage: "heart.text.square")
            }
        }
    }

    private func lastSeenRow(_ name: String, _ date: Date) -> some View {
        ViewThatFits(in: .horizontal) {
            HStack {
                Text(name)
                Spacer()
                Text(date, style: .relative).foregroundStyle(.secondary)
                FreshnessChip(date: date)
            }
            VStack(alignment: .leading, spacing: 6) {
                Text(name)
                Text(date, style: .relative).foregroundStyle(.secondary)
                FreshnessChip(date: date)
            }
        }
        .accessibilityElement(children: .combine)
    }

    private func shortName(_ type: String) -> String {
        TypeDiagnosticsRow.shortName(type)
    }
}
