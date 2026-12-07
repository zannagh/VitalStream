import SwiftUI
import VitalStreamKit

/// One key waiting for approval: its name and kind, what it reads, why it waits, and its eight words.
struct CredentialApprovalRow: View {
    let entry: CredentialForPhone
    let isWorking: Bool
    let approve: () -> Void

    var body: some View {
        VStack(alignment: .leading, spacing: 6) {
            Text(entry.name).font(.headline)
            Text("\(entry.kind == "webhook" ? "Webhook" : "API key") · reads \(entry.groups.joined(separator: ", "))")
                .font(.subheadline)
            if let url = entry.webhookUrl {
                Text(url).font(.caption).foregroundStyle(.secondary)
            }
            Text(entry.pausedFor == "key-change" ? "Waiting since this iPhone changed its keys." : "Waiting since the keys moved to this iPhone.")
                .font(.caption)
            Text(((try? entry.words()) ?? []).joined(separator: " "))
                .font(.body.monospaced())
            Button(isWorking ? "Approving…" : "Approve this key", action: approve)
                .disabled(isWorking)
        }
    }
}
