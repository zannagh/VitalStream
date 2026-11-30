import SwiftUI
import VitalStreamKit

/// A typed address, shown back before anything is sent to it.
struct ConfirmServerView: View {
    let server: ServerAddress

    @Environment(PairingStore.self) private var pairing

    var body: some View {
        Form {
            Section("Connect to this server?") {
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
