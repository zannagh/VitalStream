import SwiftUI
import VitalStreamKit

struct DeleteAccountSection: View {
    let server: ServerAddress

    @Environment(\.openURL) private var openURL

    var body: some View {
        Section {
            Button("Delete account", systemImage: "trash", role: .destructive) {
                openURL(SignUpAdvice.deleteAccountPage(on: server))
            }
        } footer: {
            Text("Confirm deletion on your server’s web page. Your account and its records are deleted 7 days later. "
                + "You can cancel until then. Apple Health on this iPhone keeps its data.")
        }
    }
}
