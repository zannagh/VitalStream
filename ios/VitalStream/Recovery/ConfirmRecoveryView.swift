import SwiftUI
import VitalStreamKit

/// The question before this iPhone becomes an account's recovery device: host, full URL and the queue-signing key's
/// fingerprint as words, and a warning when the code is for another server than the one chosen before scanning.
struct ConfirmRecoveryView: View {
    let proposal: PhoneSetupProposal

    @Environment(PairingStore.self) private var pairing

    var body: some View {
        Form {
            NoticeSection()
            Section {
                ScreenHeader(
                    symbol: "arrow.triangle.2.circlepath", title: "Recover on this iPhone?",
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
                Text(proposal.queueSigningWords.joined(separator: " "))
                    .font(.title3.monospaced())
                    .textSelection(.enabled)
            } header: {
                Text("Server key fingerprint")
            } footer: {
                Text("This iPhone becomes the account's recovery device for a week; the web page and your old iPhone are "
                    + "told. With your recovery kit it then takes over the keys, or your old iPhone hands them over.")
            }
            Section {
                Button("Yes, recover with this server", systemImage: "checkmark.circle") {
                    Task { await pairing.confirmRecovery() }
                }
                Button("No, stop", systemImage: "xmark.circle", role: .destructive) {
                    Task { await pairing.cancel() }
                }
            }
            .disabled(pairing.isWorking)
        }
    }
}
