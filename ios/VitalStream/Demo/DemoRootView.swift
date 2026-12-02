import SwiftUI
import VitalStreamKit

/// The whole app on synthetic data, for App Review and screenshots. It uses nothing of `AppServices`: no pairing, no
/// credentials, no HealthKit, no network. It is not stored: closing the app leaves it.
struct DemoRootView: View {
    let leave: () -> Void

    @State private var notices = NoticeCenter(source: DemoNoticeSource(), log: SeenNotices())

    var body: some View {
        NavigationStack {
            List {
                Section {
                    SyncPill(summary: SyncSummary.make(isOnline: true, isSyncing: false, stop: nil, hasCompleted: true))
                    LabeledContent("Last complete sync") { Text("12 minutes ago") }
                } header: {
                    Label("Sync", systemImage: "arrow.triangle.2.circlepath")
                }
                Section {
                    ForEach(DemoData.readings) { reading in
                        DemoReadingRow(reading: reading)
                    }
                } header: {
                    Label("Last received from Health", systemImage: "heart.text.square")
                }
                Section {
                    NoticesLink(center: notices)
                    NavigationLink {
                        DemoSettingsView()
                    } label: {
                        Label("Settings", systemImage: "gearshape")
                    }
                }
                Section {
                    Button("Leave demo", systemImage: "xmark.circle", action: leave)
                } footer: {
                    Text("The demo shows made-up data. Nothing is read from Health or sent anywhere.")
                }
            }
            .privacyCover()
            .navigationTitle("VitalStream")
            .navigationBarTitleDisplayMode(.inline)
        }
        .demoBanner()
    }
}

private struct DemoReadingRow: View {
    let reading: DemoData.Reading

    var body: some View {
        let date = Date().addingTimeInterval(-Double(reading.hoursAgo) * 3_600)
        ViewThatFits(in: .horizontal) {
            HStack {
                Text(reading.name)
                Spacer()
                Text(date, style: .relative).foregroundStyle(.secondary)
                FreshnessChip(date: date)
            }
            VStack(alignment: .leading, spacing: 6) {
                Text(reading.name)
                Text(date, style: .relative).foregroundStyle(.secondary)
                FreshnessChip(date: date)
            }
        }
        .accessibilityElement(children: .combine)
    }
}
