import SwiftUI
import VitalStreamKit

struct PassphraseView: View {
    let server: ServerAddress

    @Environment(PairingStore.self) private var pairing
    @State private var passphrase = ""

    var body: some View {
        Form {
            NoticeSection()
            Section {
                ScreenHeader(
                    symbol: "lock.shield", title: "Enter your passphrase",
                    message: "The server uses it once, to unlock your account and offer pairing.")
            }
            Section {
                SecureField("Passphrase", text: $passphrase)
                    .textContentType(.password)
                    .textInputAutocapitalization(.never)
                    .autocorrectionDisabled()
                    .onSubmit(submit)
                Button("Continue", action: submit)
                    .disabled(passphrase.isEmpty || pairing.isWorking)
            } footer: {
                Text("Your passphrase goes to \(server.host) to unlock this one sign-in. This iPhone does not keep it.")
            }
            Section {
                Button("Cancel", role: .cancel) {
                    Task { await pairing.cancel() }
                }
            }
        }
    }

    private func submit() {
        let entered = passphrase
        passphrase = ""
        Task { await pairing.submit(passphrase: entered) }
    }
}
