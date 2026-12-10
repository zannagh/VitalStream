import SwiftUI
import VitalStreamKit

/// The setup question (trust on first use): host, full URL and the queue-signing key's fingerprint as words, and a
/// warning when the code is for another server than the one chosen before scanning.
struct ConfirmSetupView: View {
    let proposal: PhoneSetupProposal

    @Environment(PairingStore.self) private var pairing

    var body: some View {
        Form {
            NoticeSection()
            Section {
                ScreenHeader(
                    symbol: "checkmark.shield", title: "Check before you set up",
                    message: "Compare the address and the words with your server's setup page.")
            }
            if let mismatch = proposal.mismatch {
                Section {
                    Label("This code is for \(mismatch.code), not \(mismatch.chosen).", systemImage: "exclamationmark.triangle")
                        .foregroundStyle(.orange)
                } footer: {
                    Text("Continue only if \(mismatch.code) is the server you made your account on.")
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
                Text("This iPhone makes your account's keys and sends your health data here, encrypted with them. "
                    + "Continue only if the address is your server and the code came from your setup page.")
            }
            Section {
                Button("Yes, set up with this server", systemImage: "checkmark.circle") {
                    Task { await pairing.confirmSetup() }
                }
                Button("No, stop", systemImage: "xmark.circle", role: .destructive) {
                    Task { await pairing.cancel() }
                }
            }
            .disabled(pairing.isWorking)
        }
    }
}
