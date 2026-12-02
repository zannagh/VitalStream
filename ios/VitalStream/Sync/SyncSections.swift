import SwiftUI
import VitalStreamKit

/// The sync status, the button, and what each type last sent.
struct SyncSections: View {
    let record: PairingRecord

    @State private var connectivity = ConnectivityMonitor()
    @State private var isEnabled = AppServices.shared.consent.isGiven
    @State private var failure: String?
    @State private var serverAnswers: Bool?

    private var coordinator: SyncCoordinator {
        AppServices.shared.coordinator
    }

    var body: some View {
        if case .confirmationRequired(let change) = coordinator.stop {
            KeyChangeSection(change: change) {
                Task { await coordinator.confirmKeyChange() }
            }
        }
        status
        lastSeen
        Section {
            NavigationLink {
                SyncDiagnosticsView()
            } label: {
                Label("Sync diagnostics", systemImage: "stethoscope")
            }
        }
    }

    private var status: some View {
        let summary = SyncSummary.make(
            isOnline: connectivity.isOnline, isSyncing: coordinator.isSyncing, stop: coordinator.stop,
            hasCompleted: coordinator.lastCompleted != nil)
        return Section {
            SyncPill(summary: summary)
            Text(summary.detail).font(.footnote).foregroundStyle(.secondary)
            if serverAnswers == false {
                Label("The server does not answer right now.", systemImage: "wifi.exclamationmark")
                    .font(.footnote)
            }
            if let date = coordinator.lastCompleted {
                LabeledContent("Last complete sync") { Text(date, style: .relative) }
            }
            if let failure {
                Label(failure, systemImage: "exclamationmark.triangle.fill")
                    .font(.footnote)
                    .foregroundStyle(.red)
            }
            button
        } header: {
            Label("Sync", systemImage: "arrow.triangle.2.circlepath")
        }
        .onAppear {
            connectivity.start()
            // After a new pairing, nothing of the old one stays on screen.
            coordinator.loadSaved()
        }
        .onDisappear { connectivity.stop() }
        .task(id: coordinator.stop) { await probe() }
    }

    @ViewBuilder
    private var button: some View {
        if isEnabled {
            Button("Sync now", systemImage: "arrow.clockwise") {
                Task { await coordinator.syncNow() }
            }
            .disabled(coordinator.isSyncing)
            Button("Allow new types in Health", systemImage: "heart.text.square") {
                Task { await allowNewTypes() }
            }
            Text("After an update, Health lists the types it added. Ones you already answered are not asked again.")
                .font(.footnote).foregroundStyle(.secondary)
        } else {
            Button("Allow access to Health and start syncing", systemImage: "heart.text.square") {
                Task { await start() }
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

    private func start() async {
        do {
            try await AppServices.shared.startSyncing()
            isEnabled = true
            failure = nil
        } catch {
            failure = "Access to Health could not be requested."
        }
    }

    private func allowNewTypes() async {
        do {
            try await AppServices.shared.allowNewTypes()
            failure = nil
        } catch {
            failure = "Access to Health could not be requested."
        }
    }

    private func probe() async {
        serverAnswers = nil
        if coordinator.stop == .offline || coordinator.stop == .tryLater {
            serverAnswers = await ServerHealth.isReachable(record.server.url)
        }
    }
}
