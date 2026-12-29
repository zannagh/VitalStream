import SwiftUI
import VitalStreamKit

/// API keys and webhooks that wait for this phone after the move, a key change, or being stopped here. Opening one asks for
/// two of the words its client tool prints, shows what it would read, and approves it with Face ID. Shown only while the
/// server lists something to approve.
struct CredentialApprovalSection: View {
    let record: PairingRecord
    var showsEmptyState = false

    @State private var entries: [CredentialForPhone] = []
    @State private var open: CredentialForPhone?

    var body: some View {
        Group {
            if !entries.isEmpty {
                Section {
                    ForEach(entries) { entry in
                        Button { open = entry } label: { CredentialApprovalRow(entry: entry) }
                    }
                } header: {
                    Text("API keys and webhooks")
                } footer: {
                    Text("Approve only a key whose words match the ones its client tool prints. A webhook that waits more than 7 days stops for good.")
                }
            } else if showsEmptyState {
                Text("No API keys or webhooks are listed for this phone.")
            }
        }
        .task { await load() }
        .sheet(item: $open) { entry in
            if let flow = try? AppServices.shared.pairing.credentialReapproval(record: record) {
                CredentialApprovalSheet(entry: entry, flow: flow) { Task { await load() } }
            }
        }
    }

    private func load() async {
        let flow = try? AppServices.shared.pairing.credentialReapproval(record: record)
        entries = (try? await flow?.list()) ?? []
    }
}
