import SwiftUI

/// The App Lock switch in Settings.
struct AppLockSection: View {
    let lock: AppLock

    private var isOn: Binding<Bool> {
        Binding(get: { lock.isArmed }, set: { on in Task { await lock.setEnabled(on) } })
    }

    var body: some View {
        Section {
            Toggle("App Lock", isOn: isOn).disabled(lock.isChecking)
            // While locked, the cover says it.
            if !lock.isLocked, let failure = lock.failure {
                Text(failure).font(.footnote).foregroundStyle(.red)
            }
        } footer: {
            Text("Asks for Face ID or your passcode when you open VitalStream. Writes of sensitive types always ask, with or without it.")
        }
    }
}
