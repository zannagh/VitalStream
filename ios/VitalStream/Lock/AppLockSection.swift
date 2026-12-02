import SwiftUI

/// The App Lock switch on the paired screen. (The settings screen is I5; this moves there then.)
struct AppLockSection: View {
    let lock: AppLock

    var body: some View {
        Section {
            Toggle("App Lock", isOn: Binding(
                get: { lock.isArmed },
                set: { on in Task { await lock.setEnabled(on) } }))
                .disabled(lock.isChecking)
            if let failure = lock.failure, !lock.isLocked {
                Text(failure).font(.footnote).foregroundStyle(.red)
            }
        } footer: {
            Text("Asks for Face ID or your passcode when you open VitalStream. Writes of sensitive types always ask, with or without it.")
        }
    }
}
