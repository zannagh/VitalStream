import SwiftUI
import VitalStreamKit

/// The recoveries set aside on this iPhone: on the start page, where one can be continued, and in the settings.
struct SetAsideSection: View {
    let canContinue: Bool

    @Environment(PairingStore.self) private var pairing
    @State private var deleting: SetAsideRecovery?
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
                if canContinue {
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
                if !canContinue && entry.id == pairing.setAside.last?.id {
                    Text("To continue a recovery, leave the server this iPhone uses now first.")
                }
            }
        }
        .sheet(item: $deleting) { DeleteSetAsideView(entry: $0) }
    }

    private func title(_ entry: SetAsideRecovery) -> String {
        entry.server.map { "Recovery on \($0.host)" } ?? "A recovery that cannot be opened now"
    }

    private func resume(_ entry: SetAsideRecovery) async {
        guard let folder = try? PhoneKeysFolder.url() else { return }
        isWorking = true
        defer { isWorking = false }
        await pairing.continueRecovery(
            entry.id, slotFolder: folder, protectedDataAvailable: UIApplication.shared.isProtectedDataAvailable)
    }
}
