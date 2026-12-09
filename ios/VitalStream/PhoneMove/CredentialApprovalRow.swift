import SwiftUI
import VitalStreamKit

/// One key waiting for the phone: its name and kind, what it asks to read, and why it waits. Opening it starts the approval.
struct CredentialApprovalRow: View {
    let entry: CredentialForPhone

    var body: some View {
        VStack(alignment: .leading, spacing: 4) {
            Text(entry.name).font(.headline)
            Text("\(Self.kind(entry)) · asks to \(entry.isWriter ? "write" : "read") \(entry.groups.joined(separator: ", "))")
                .font(.subheadline)
            if let url = entry.webhookUrl {
                Text(url).font(.caption).foregroundStyle(.secondary)
            }
            if let maker = Self.maker(entry) {
                Text(maker).font(.caption).foregroundStyle(.secondary)
            }
            Text(Self.reason(entry.pausedFor)).font(.caption)
        }
    }

    static func kind(_ entry: CredentialForPhone) -> String {
        entry.isWriter ? "Write client" : entry.kind == "webhook" ? "Webhook" : "API key"
    }

    /// Who made it, when an agent did with a management key.
    static func maker(_ entry: CredentialForPhone) -> String? {
        entry.madeBy.map { "Made by an agent with the management key \($0), not by you on the web." }
    }

    static func reason(_ pausedFor: String?) -> String {
        switch pausedFor {
        case "key-change": "Waiting since this iPhone changed its keys."
        case "ended-by-phone": "Stopped on this iPhone."
        case "new": "New, made on the web: compare the words, then approve it."
        default: "Waiting since the keys moved to this iPhone."
        }
    }
}
