import SwiftUI
import VitalStreamKit

/// The sync status and the button.
struct SyncStatusSection: View {
    let record: PairingRecord

    @State private var connectivity = ConnectivityMonitor()
    @State private var isEnabled = AppServices.shared.consent.isGiven
    @State private var failure: String?
    /// Answers the last tap on "Sync now".
    @State private var feedback: String?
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
    }

    private var status: some View {
        let summary = SyncSummary.make(
            isOnline: connectivity.isOnline, isSyncing: coordinator.isSyncing, phase: coordinator.phase,
            stop: coordinator.stop, hasCompleted: coordinator.lastCompleted != nil)
        return Section {
            SyncPill(summary: summary)
            Text(summary.detail).font(.footnote).foregroundStyle(.secondary)
            if serverAnswers == false {
                Label("The server is not available right now.", systemImage: "wifi.exclamationmark")
                    .font(.footnote)
            }
            if let date = coordinator.lastCompleted {
                LabeledContent("Last complete sync") { Text(date, style: .relative) }
            }
            if let error = coordinator.lastError {
                LabeledContent("Last error") { Text(error.date, style: .relative) }
                // While it is why the sync stopped, the line under the chip says it already.
                if error.text != summary.detail {
                    Text(error.text).font(.footnote).foregroundStyle(.secondary)
                }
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
            syncNow
            if let feedback {
                Text(feedback).font(.footnote).foregroundStyle(.secondary)
            }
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

    private var syncNow: some View {
        let control = SyncNowControl.make(
            isSyncing: coordinator.isSyncing, isStuck: coordinator.isStuck, phase: coordinator.phase)
        return Button {
            Task { await runNow() }
        } label: {
            HStack(spacing: 8) {
                if control.showsProgress {
                    ProgressView()
                } else {
                    Image(systemName: "arrow.clockwise")
                }
                Text(control.title)
            }
            .frame(maxWidth: .infinity)
        }
        .buttonStyle(.borderedProminent)
        .controlSize(.large)
        .disabled(!control.isEnabled)
    }

    private func runNow() async {
        feedback = SyncNowControl.started
        let completed = await coordinator.syncNow()
        feedback = SyncNowControl.outcome(completed: completed, stop: coordinator.stop)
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
        // Only where no answer came; a busy or failing server did answer.
        if coordinator.stop == .offline || coordinator.stop == .serverTimedOut {
            let healthy = await ServerHealth.isHealthy(record.server.url)
            // A probe for an earlier status says nothing about the newer one.
            guard !Task.isCancelled else {
                return
            }
            serverAnswers = healthy
        }
    }
}
