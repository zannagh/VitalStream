import LocalAuthentication
import SwiftUI
import VitalStreamKit

/// A pending reset or deletion of the account, or a held unpairing of this iPhone, with the button to cancel or refuse it.
/// Requesting one is done on the web page. With `ownerReason`, the owner confirms with Face ID or the passcode first.
struct PendingRequestSection: View {
    let title: String
    let cancelTitle: String
    let date: Date
    let pending: PendingRequest
    let center: NoticeCenter
    var message = "The account stays as it is. Requesting it again is done on the server's web page."
    var ownerReason: String?

    @State private var isConfirming = false

    var body: some View {
        Section {
            Label {
                Text(title + " " + date.formatted(date: .abbreviated, time: .shortened) + ".")
            } icon: {
                Image(systemName: "exclamationmark.triangle.fill").foregroundStyle(.orange)
            }
            Button(cancelTitle, role: .destructive) {
                isConfirming = true
            }
            .confirmationDialog(cancelTitle + "?", isPresented: $isConfirming, titleVisibility: .visible) {
                Button(cancelTitle) {
                    Task { await confirm() }
                }
            } message: {
                Text(message)
            }
        }
    }

    private func confirm() async {
        if let ownerReason {
            let owner = LAContext()
            guard (try? await owner.evaluatePolicy(.deviceOwnerAuthentication, localizedReason: ownerReason)) == true else {
                return
            }
        }
        await center.cancel(pending)
    }
}
