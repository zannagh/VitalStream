import SwiftUI
import VitalStreamKit

/// For an owner who lost the iPhone with the keys: signing in says which account this is, and this iPhone then becomes
/// its recovery device. It does not pair the phone; pairing is by QR code only.
struct SignInView: View {
    let server: ServerAddress

    @Environment(PairingStore.self) private var pairing

    var body: some View {
        Form {
            NoticeSection()
            Section {
                ScreenHeader(
                    symbol: "arrow.triangle.2.circlepath", title: "Recover with your recovery kit",
                    message: "Sign in to say which account this iPhone recovers.")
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
                Text("Only for accounts whose keys are on an iPhone. This iPhone becomes the account's recovery device "
                    + "for a week; the web page and your old iPhone are told. You need the recovery kit you wrote down. "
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
