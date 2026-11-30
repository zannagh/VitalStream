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
    }

    private var status: some View {
        let summary = SyncSummary.make(
            isOnline: connectivity.isOnline, isSyncing: coordinator.isSyncing, stop: coordinator.stop,
            hasCompleted: coordinator.lastCompleted != nil)
        return Section("Sync") {
            SyncPill(summary: summary)
            Text(summary.detail).font(.footnote)
            if serverAnswers == false {
                Text("The server does not answer right now.").font(.footnote)
            }
            if let date = coordinator.lastCompleted {
                LabeledContent("Last complete sync") { Text(date, style: .relative) }
            }
            if let failure {
                Text(failure).font(.footnote).foregroundStyle(.red)
            }
            button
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
            Button("Sync now") {
                Task { await coordinator.sync() }
            }
            .disabled(coordinator.isSyncing)
        } else {
            Button("Allow access to Health and start syncing") {
                Task { await start() }
            }
        }
    }

    @ViewBuilder
    private var lastSeen: some View {
        if !coordinator.lastSeen.isEmpty {
            Section("Last received from Health") {
                ForEach(coordinator.lastSeen.keys.sorted(), id: \.self) { type in
                    if let date = coordinator.lastSeen[type] {
                        LabeledContent(shortName(type)) { Text(date, style: .relative) }
                    }
                }
            }
        }
    }

    private func shortName(_ type: String) -> String {
        type.replacingOccurrences(
            of: "^HK(Quantity|Category)TypeIdentifier|^HK|TypeIdentifier$", with: "", options: .regularExpression)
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

    private func probe() async {
        serverAnswers = nil
        if coordinator.stop == .offline || coordinator.stop == .tryLater {
            serverAnswers = await ServerHealth.isReachable(record.server.url)
        }
    }
}
