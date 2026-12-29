import SwiftUI
import VitalStreamKit

/// The whole app on synthetic data, for App Review and screenshots. It uses nothing of the real services: no pairing,
/// no credentials, no network; Health only for the read-access sheet (`DemoHealth`). It is not stored: leaving it or
/// closing the app ends it.
struct DemoRootView: View {
    let session: DemoSession
    let health: DemoHealth
    var snapshotServer: String? = nil
    let leave: () -> Void

    @State private var notices = NoticeCenter(source: DemoNoticeSource(), log: SeenNotices())

    var body: some View {
        NavigationStack {
            List {
                syncSection
                DemoUploadsSection()
                Section {
                    ForEach(DemoData.readings) { reading in
                        DemoReadingRow(
                            name: reading.name, hoursAgo: snapshotServer == nil ? reading.hoursAgo : min(reading.hoursAgo, 18))
                    }
                } header: {
                    Label("Last received from Health", systemImage: "heart.text.square")
                }
                links
                if snapshotServer == nil {
                    Section {
                        Button("Leave demo", systemImage: "xmark.circle", action: leave)
                    } footer: {
                        Text("The demo shows made-up data. Nothing is sent anywhere, and leaving it keeps nothing.")
                    }
                }
            }
            .privacyCover()
            .navigationTitle("VitalStream")
            .navigationBarTitleDisplayMode(.inline)
        }
        .demoBanner(isShown: snapshotServer == nil)
    }

    private var syncSection: some View {
        Section {
            SyncPill(summary: SyncSummary.make(isOnline: true, isSyncing: false, stop: nil, hasCompleted: true))
            LabeledContent("Last complete sync") { Text("12 minutes ago") }
        } header: {
            Label("Sync", systemImage: "arrow.triangle.2.circlepath")
        } footer: {
            Text("Paired with \(snapshotServer ?? DemoData.serverName).")
        }
    }

    private var links: some View {
        Section {
            NavigationLink {
                DemoDiagnosticsView(session: session)
            } label: {
                Label("Sync diagnostics", systemImage: "stethoscope")
            }
            NavigationLink {
                DemoKitView()
            } label: {
                Label("Recovery kit", systemImage: "key")
            }
            NoticesLink(center: notices)
            NavigationLink {
                DemoSettingsView(health: health)
            } label: {
                Label("Settings", systemImage: "gearshape")
            }
        }
    }
}

private struct DemoReadingRow: View {
    let name: String
    let hoursAgo: Int

    var body: some View {
        let date = Date().addingTimeInterval(-Double(hoursAgo) * 3_600)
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
}
