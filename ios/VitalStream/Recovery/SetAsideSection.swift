import SwiftUI
import VitalStreamKit

/// The recoveries set aside on this iPhone: on the start page, where one can be continued, and in the settings.
struct SetAsideSection: View {
    let canContinue: Bool

    @Environment(PairingStore.self) private var pairing
    @State private var deleting: SetAsideRecovery?
    @State private var asking: SetAsideRecovery?
    @State private var isWorking = false

    var body: some View {
        ForEach(pairing.setAside) { entry in
            Section {
                VStack(alignment: .leading, spacing: 2) {
                    Text(title(entry)).fontWeight(.semibold)
                    if let date = entry.setAsideAt {
                        Text("Set aside on \(date.formatted(date: .long, time: .omitted))").foregroundStyle(.secondary)
                    }
                }
                .accessibilityElement(children: .combine)
                if entry.isKeysOnly {
                    Text("The app cannot use these keys. Only the recovery kit that belongs to them can still open their data.")
                } else if canContinue {
                    Button("Continue this recovery") { Task { await resume(entry) } }
                        .disabled(isWorking)
                }
                Button("Delete its keys…", role: .destructive) {
                    pairing.clearNotice()
                    deleting = entry
                }
                .disabled(isWorking)
            } header: {
                if entry.id == pairing.setAside.first?.id {
                    Text("Set aside")
                }
            } footer: {
                if !canContinue && entry.id == pairing.setAside.last(where: { !$0.isKeysOnly })?.id {
                    Text("To continue a recovery, leave the server this iPhone uses now first.")
                }
            }
        }
        .sheet(item: $deleting) { DeleteSetAsideView(entry: $0) }
        .sheet(item: $asking) { ContinueOverKeysView(entry: $0) }
    }

    private func title(_ entry: SetAsideRecovery) -> String {
        guard let host = entry.server?.host else {
            return "A recovery that cannot be opened now"
        }
        return entry.isKeysOnly ? "Other keys for \(host)" : "Recovery on \(host)"
    }

    private func resume(_ entry: SetAsideRecovery) async {
        guard let folder = try? PhoneKeysFolder.url() else { return }
        isWorking = true
        defer { isWorking = false }
        let asks = await pairing.continueRecovery(
            entry.id, slotFolder: folder, protectedDataAvailable: UIApplication.shared.isProtectedDataAvailable)
        if asks {
            asking = entry
        }
    }
}
