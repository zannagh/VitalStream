import SwiftUI
import VitalStreamKit

/// The chosen server, shown back before signing in to it to recover an account.
struct ConfirmServerView: View {
    let server: ServerAddress

    @Environment(PairingStore.self) private var pairing

    var body: some View {
        Form {
            Section {
                ScreenHeader(
                    symbol: "server.rack", title: "Connect to this server?",
                    message: "Only continue if your account is on this server.")
            }
            Section("Address") {
                ServerIdentityView(host: server.host, fullURL: server.url.absoluteString)
            }
            Section {
                Button("Connect") {
                    pairing.confirmServer()
                }
                Button("Change address", role: .cancel) {
                    Task { await pairing.cancel() }
                }
            }
        }
    }
}
