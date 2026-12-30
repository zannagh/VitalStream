import SwiftUI
import VitalStreamKit

/// Leaving a recovery: harmless while nothing was sent; otherwise it is set aside with its keys, after Face ID.
struct LeaveRecoveryView: View {
    let leaveCase: RecoveryLeaveCase
    let host: String

    @Environment(PairingStore.self) private var pairing
    @Environment(\.dismiss) private var dismiss
    @State private var isWorking = false

    var body: some View {
        NavigationStack {
            Form {
                NoticeSection()
                if leaveCase == .nothingSent {
                    nothingSent
                } else {
                    possiblySent
                }
            }
            .navigationTitle(leaveCase == .nothingSent ? "Leave this recovery?" : "Set this recovery aside?")
            .navigationBarTitleDisplayMode(.inline)
        }
        .interactiveDismissDisabled(isWorking)
    }

    @ViewBuilder
    private var nothingSent: some View {
        Section {
            Text("Nothing was sent to the server yet. This iPhone holds no keys of the account.")
            Text("Your recovery kit stays valid. You can start again with it at any time.")
        }
        ChoiceButtons(
            main: "Leave the recovery", other: "Stay here", isWorking: isWorking, onMain: { Task { await leave() } },
            onOther: { dismiss() })
    }

    @ViewBuilder
    private var possiblySent: some View {
        Section {
            WarningRow(text: "This iPhone may hold the only keys to your data on \(host).")
            Text("The keys stay on this iPhone. Nothing is deleted.")
            Text("You can continue from the start page if the server comes back.")
            Text("Keep both recovery kits, the old one and the new one.")
            Text("Do not delete the app: that deletes the keys.")
        } footer: {
            Text("Your data in Apple Health is not touched.")
        }
        ChoiceButtons(
            main: "Set aside with Face ID", other: "Stay here", isWorking: isWorking, onMain: { Task { await leave() } },
            onOther: { dismiss() })
    }

    // The store decides again at this tap and says why when it does not leave.
    private func leave() async {
        guard let folder = try? PhoneKeysFolder.url() else { return }
        isWorking = true
        defer { isWorking = false }
        let available = UIApplication.shared.isProtectedDataAvailable
        let left = leaveCase == .nothingSent
            ? pairing.leaveRecovery(slotFolder: folder, protectedDataAvailable: available)
            : await pairing.setRecoveryAside(slotFolder: folder, protectedDataAvailable: available)
        if left {
            dismiss()
        }
    }
}
