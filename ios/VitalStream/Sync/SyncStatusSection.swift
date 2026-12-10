import SwiftUI
import VitalStreamKit

/// The Sync section: a key change to confirm if there is one, the status chip with what it means, when the last sync
/// completed and the last error, whether the server answers when nothing came back, and the actions (`SyncActions`).
struct SyncStatusSection: View {
    let record: PairingRecord

    @State private var connectivity = ConnectivityMonitor()
    /// After a status of no answer: whether the server's liveness route answers. Nil while unknown or not asked.
    @State private var serverAnswers: Bool?
    @State private var failure: String?

    private var coordinator: SyncCoordinator { AppServices.shared.coordinator }

    private var summary: SyncSummary {
        SyncSummary.make(
            isOnline: connectivity.isOnline, isSyncing: coordinator.isSyncing, phase: coordinator.phase, stop: coordinator.stop,
            hasCompleted: coordinator.lastCompleted != nil)
    }

    var body: some View {
        if case .confirmationRequired(let change) = coordinator.stop {
            KeyChangeSection(change: change) {
                Task { await coordinator.confirmKeyChange() }
            }
        }
        Section {
            overview
            if let failure {
                Label(failure, systemImage: "exclamationmark.triangle.fill").font(.footnote).foregroundStyle(.red)
            }
            SyncActions(failure: $failure)
        } header: {
            Label("Sync", systemImage: "arrow.triangle.2.circlepath")
        }
        .onAppear {
            connectivity.start()
            // A new pairing shows nothing of the one before.
            coordinator.loadSaved()
        }
        .onDisappear { connectivity.stop() }
        .task(id: coordinator.stop) { await checkServer() }
    }

    @ViewBuilder
    private var overview: some View {
        let summary = summary
        SyncPill(summary: summary)
        Text(summary.detail).font(.footnote).foregroundStyle(.secondary)
        if serverAnswers == false {
            Label("The server is not available right now.", systemImage: "wifi.exclamationmark").font(.footnote)
        }
        if let completed = coordinator.lastCompleted {
            LabeledContent("Last complete sync") { Text(completed, style: .relative) }
        }
        if let error = coordinator.lastError {
            LabeledContent("Last error") { Text(error.date, style: .relative) }
            // Not repeated when the line under the chip already says it.
            if error.text != summary.detail {
                Text(error.text).font(.footnote).foregroundStyle(.secondary)
            }
        }
    }

    // Asked only when no answer came at all; a busy or failing server did answer.
    private func checkServer() async {
        serverAnswers = nil
        guard coordinator.stop == .offline || coordinator.stop == .serverTimedOut else {
            return
        }
        let answers = await ServerHealth.isHealthy(record.server.url)
        // An answer for an earlier status says nothing about the current one.
        if !Task.isCancelled {
            serverAnswers = answers
        }
    }
}
