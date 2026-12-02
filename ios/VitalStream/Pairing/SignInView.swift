import SwiftUI
import VitalStreamKit

/// Signing in only says which account this is. It does not pair the phone.
struct SignInView: View {
    let server: ServerAddress

    @Environment(PairingStore.self) private var pairing

    var body: some View {
        Form {
            NoticeSection()
            Section {
                ScreenHeader(
                    symbol: "person.badge.key", title: "Sign in",
                    message: "Say which account this phone belongs to.")
            }
            Section {
                Button("Sign in with a passkey", systemImage: "person.badge.key") {
                    Task { await pairing.signInWithPasskey() }
                }
                AppleSignInButton {
                    Task { await pairing.signInWithApple() }
                }
                .frame(height: 48)
            } header: {
                Text("Sign in to \(server.host)")
            } footer: {
                Text("Signing in says which account this is. To pair, you enter your passphrase next. "
                    + "An Apple ID works only after you linked it on the server's web page.")
            }
            .disabled(pairing.isWorking)
            Section {
                Button("Cancel", role: .cancel) {
                    Task { await pairing.cancel() }
                }
            }
        }
    }
}
