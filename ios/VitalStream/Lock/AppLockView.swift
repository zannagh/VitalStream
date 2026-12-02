import SwiftUI

/// What covers the app while it is locked or in the app switcher: nothing of the app shows.
struct AppLockView: View {
    let lock: AppLock

    var body: some View {
        VStack(spacing: 20) {
            Image(systemName: "lock.fill")
                .font(.system(size: 48))
            Text("VitalStream is locked")
                .font(.title3.bold())
            if let failure = lock.failure {
                Text(failure).font(.footnote).foregroundStyle(.secondary)
            }
            Button {
                Task { await lock.unlock() }
            } label: {
                Label("Unlock", systemImage: "faceid")
            }
            .buttonStyle(.borderedProminent)
            .disabled(lock.isChecking)
        }
        .padding(32)
        .frame(maxWidth: .infinity, maxHeight: .infinity)
        .background(Color(.systemBackground))
        .task(id: lock.isActive && lock.isLocked) {
            if lock.isActive, lock.isLocked {
                await lock.unlock()
            }
        }
    }
}
