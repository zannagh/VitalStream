import SwiftUI
import VitalStreamKit

/// Deleting the keys of a recovery that was set aside. Only ever done by hand, with Face ID.
struct DeleteSetAsideView: View {
    let entry: SetAsideRecovery

    @Environment(PairingStore.self) private var pairing
    @Environment(\.dismiss) private var dismiss
    @State private var isWorking = false

    var body: some View {
        NavigationStack {
            Form {
                NoticeSection()
                Section {
                    WarningRow(text: "This cannot be undone. If no other iPhone has the keys, only your recovery kit can still "
                        + "open the data, and only while the server exists.")
                    Text("Do this only if you are sure that \(entry.server?.host ?? "the server") is gone, or that you do not "
                        + "need its data.")
                }
                ChoiceButtons(
                    main: "Keep them", other: "Delete with Face ID", otherRole: .destructive, isWorking: isWorking,
                    onMain: { dismiss() }, onOther: { Task { await delete() } })
            }
            .navigationTitle("Delete these keys?")
            .navigationBarTitleDisplayMode(.inline)
        }
    }

    private func delete() async {
        guard let folder = try? PhoneKeysFolder.url() else { return }
        isWorking = true
        defer { isWorking = false }
        await pairing.deleteSetAside(
            entry.id, slotFolder: folder, protectedDataAvailable: UIApplication.shared.isProtectedDataAvailable)
        if !pairing.setAside.contains(where: { $0.id == entry.id }) {
            dismiss()
        }
    }
}
