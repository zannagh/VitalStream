import SwiftUI
import VitalStreamKit

/// Unpairing, after a confirmation. The pairing store then asks for Face ID or the passcode, tells the server, and
/// deletes this iPhone's keys, secrets, pins, sync state, write ledger and seen notices.
struct UnpairSection: View {
    @Environment(PairingStore.self) private var pairing
    @State private var isConfirming = false

    var body: some View {
        Section {
            Button("Unpair this iPhone", systemImage: "link.badge.plus", role: .destructive) {
                isConfirming = true
            }
            .disabled(pairing.isWorking)
            .confirmationDialog("Unpair this iPhone?", isPresented: $isConfirming, titleVisibility: .visible) {
                Button("Unpair and pair again later", role: .destructive) {
                    Task { await pairing.changeServer() }
                }
            } message: {
                Text("It stops syncing, ends background delivery and deletes its keys and queue. Data on your server stays. To use VitalStream again you pair again from the start.")
            }
        } footer: {
            Text("Needs Face ID or your passcode. App Lock stays as you set it.")
        }
    }
}
