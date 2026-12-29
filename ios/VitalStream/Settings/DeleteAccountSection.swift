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
            Text("Sign in on your server’s web page. If you land on Overview, open Security, then Delete the account. "
                + "Your account and its records are deleted after a 7-day wait. "
                + "You can cancel until then. Apple Health on this iPhone keeps its data.")
        }
    }
}
