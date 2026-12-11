import SwiftUI
import VitalStreamKit

/// Changing the server, after a confirmation. The pairing store then asks for Face ID or the passcode, tells the old
/// server, sets this account's phone keys aside (archived, not deleted) and deletes this iPhone's device key, secrets,
/// pins, sync state, write ledger and seen notices.
struct UnpairSection: View {
    /// The server this iPhone is paired with now.
    let host: String

    @Environment(PairingStore.self) private var pairing
    @State private var isConfirming = false

    var body: some View {
        Section {
            Button("Change server", systemImage: "server.rack", role: .destructive) {
                isConfirming = true
            }
            .disabled(pairing.isWorking)
            .confirmationDialog("Unpair this iPhone from \(host)?", isPresented: $isConfirming, titleVisibility: .visible) {
                Button("Unpair and change server", role: .destructive) {
                    Task {
                        await pairing.changeServer(
                            slotFolder: try? PhoneMoveView.folder(),
                            protectedDataAvailable: UIApplication.shared.isProtectedDataAvailable)
                    }
                }
            } message: {
                Text("If this iPhone holds your account's keys, they and your recovery kit belong to the account on "
                    + "\(host), not to another server. They are kept on this iPhone, set aside, so that account can still "
                    + "be recovered with its kit. This iPhone stops syncing, ends background delivery and deletes its "
                    + "pairing and queue. Data on \(host) stays.")
            }
        } footer: {
            Text("Needs Face ID or your passcode. App Lock stays as you set it.")
        }
    }
}
