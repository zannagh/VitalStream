import SwiftUI
import VitalStreamKit

/// A pending reset or deletion of the account, with the button to cancel it. Requesting one is done on the web page.
struct PendingRequestSection: View {
    let title: String
    let cancelTitle: String
    let date: Date
    let pending: PendingRequest
    let center: NoticeCenter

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
                    Task { await center.cancel(pending) }
                }
            } message: {
                Text("The account stays as it is. Requesting it again is done on the server's web page.")
            }
        }
    }
}
