import SwiftUI
import VitalStreamKit

/// The question before a recovery is continued while this iPhone holds other keys of the same account: they are kept as an
/// entry of their own, which the app cannot use.
struct ContinueOverKeysView: View {
    let entry: SetAsideRecovery

    @Environment(PairingStore.self) private var pairing
    @Environment(\.dismiss) private var dismiss
    @State private var isWorking = false

    var body: some View {
        NavigationStack {
            Form {
                NoticeSection()
                Section {
                    WarningRow(text: "This iPhone also holds other keys for \(entry.server?.host ?? "this server").")
                    Text("If you continue, they are set aside as an entry of their own. Nothing is deleted.")
                    Text("The app cannot use them there. Only the recovery kit that belongs to them can still open their data.")
                    Text("Keep all your recovery kits.")
                }
                ChoiceButtons(
                    main: "Continue", other: "Not now", isWorking: isWorking, onMain: { Task { await resume() } },
                    onOther: { dismiss() })
            }
            .navigationTitle("Continue this recovery?")
            .navigationBarTitleDisplayMode(.inline)
        }
        .interactiveDismissDisabled(isWorking)
    }

    private func resume() async {
        guard let folder = try? PhoneKeysFolder.url() else { return }
        isWorking = true
        defer { isWorking = false }
        await pairing.continueRecovery(
            entry.id, keepingOtherKeys: true, slotFolder: folder,
            protectedDataAvailable: UIApplication.shared.isProtectedDataAvailable)
        if case .recovering = pairing.state {
            dismiss()
        }
    }
}
