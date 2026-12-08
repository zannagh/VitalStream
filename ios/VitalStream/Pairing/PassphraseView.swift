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
                Button("Recover with my recovery kit", systemImage: "arrow.triangle.2.circlepath") {
                    Task { await pairing.becomeRecoveryDevice() }
                }
                .disabled(pairing.isWorking)
            } header: {
                Text("Lost the iPhone that holds your keys?")
            } footer: {
                Text("Only for accounts whose keys moved to an iPhone. This iPhone becomes the account's recovery device for a week; the web page and your old iPhone are told. You need the recovery kit you wrote down.")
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
