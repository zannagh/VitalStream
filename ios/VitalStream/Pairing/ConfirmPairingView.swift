import SwiftUI
import VitalStreamKit

/// The first-pairing question (trust on first use): host, full URL and the identity key fingerprint as words, and a
/// warning when the code is for another server than the one chosen before scanning.
struct ConfirmPairingView: View {
    let proposal: PairingProposal

    @Environment(PairingStore.self) private var pairing

    var body: some View {
        Form {
            NoticeSection()
            Section {
                ScreenHeader(
                    symbol: "checkmark.shield", title: "Check before you pair",
                    message: "Compare the address and the words with your server's web page.")
            }
            if let mismatch = proposal.mismatch {
                Section {
                    Label("This code is for \(mismatch.code), not \(mismatch.chosen).", systemImage: "exclamationmark.triangle")
                        .foregroundStyle(.orange)
                } footer: {
                    Text("Continue only if \(mismatch.code) is the server your account is on.")
                }
            }
            Section("Is this your server?") {
                ServerIdentityView(host: proposal.host, fullURL: proposal.fullURL)
            }
            Section {
                Text(proposal.identityWords.joined(separator: " "))
                    .font(.title3.monospaced())
                    .textSelection(.enabled)
            } header: {
                Text("Identity key fingerprint")
            } footer: {
                Text("This iPhone will send your health data here, encrypted with this server account's keys. "
                    + "Continue only if the address is your own server and the code came from you.")
            }
            Section {
                Button("Yes, pair with this server", systemImage: "checkmark.circle") {
                    Task { await pairing.confirmPairing() }
                }
                Button("No, stop", systemImage: "xmark.circle", role: .destructive) {
                    Task { await pairing.cancel() }
                }
            }
            .disabled(pairing.isWorking)
        }
    }
}
