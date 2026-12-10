import SwiftUI
import VitalStreamKit

/// The Sync section's buttons: before Health access, the one that asks for it and starts syncing; after, "Sync now"
/// with what its last tap did, and the one that asks for types an update added.
struct SyncActions: View {
    @Binding var failure: String?

    @State private var isEnabled = AppServices.shared.consent.isGiven
    /// What the last tap on "Sync now" did.
    @State private var feedback: String?

    private var coordinator: SyncCoordinator { AppServices.shared.coordinator }

    var body: some View {
        if isEnabled {
            syncNow
            if let feedback {
                Text(feedback).font(.footnote).foregroundStyle(.secondary)
            }
            Button("Allow new types in Health", systemImage: "heart.text.square") {
                Task { await askHealth { try await AppServices.shared.allowNewTypes() } }
            }
            Text("After an update, Health lists the types it added. Ones you already answered are not asked again.")
                .font(.footnote).foregroundStyle(.secondary)
        } else {
            Button("Allow access to Health and start syncing", systemImage: "heart.text.square") {
                Task {
                    if await askHealth({ try await AppServices.shared.startSyncing() }) {
                        isEnabled = true
                    }
                }
            }
        }
    }

    private var syncNow: some View {
        let control = SyncNowControl.make(isSyncing: coordinator.isSyncing, isStuck: coordinator.isStuck, phase: coordinator.phase)
        return Button {
            Task {
                feedback = SyncNowControl.started
                let completed = await coordinator.syncNow()
                feedback = SyncNowControl.outcome(completed: completed, stop: coordinator.stop)
            }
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

    // Runs a Health request; true when it went through.
    @discardableResult
    private func askHealth(_ request: () async throws -> Void) async -> Bool {
        do {
            try await request()
            failure = nil
            return true
        } catch {
            failure = "Access to Health could not be requested."
            return false
        }
    }
}
