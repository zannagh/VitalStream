import SwiftUI
import VitalStreamKit

/// What the approval grants, said plainly: the groups and the end. Adding groups or a later end than this iPhone granted
/// before happens only on the separate screen behind "Add", which marks the choice as widened.
struct CredentialChoiceSection: View {
    let proposal: CredentialGrantProposal
    let choice: CredentialGrantChoice
    /// A write client: it writes the groups, and its grant names all of them.
    var isWriter = false
    let change: (CredentialGrantChoice) -> Void

    var body: some View {
        Section {
            Text("\(isWriter ? "Writes" : "Reads"): \(choice.groups.joined(separator: ", "))")
            Text("Until: \(choice.expiresAt.formatted(date: .long, time: .omitted))")
            if let earlier = proposal.earlierGroups {
                Text("Before: \(earlier.joined(separator: ", "))\(proposal.earlierExpiresAt.map { ", until \($0.formatted(date: .long, time: .omitted))" } ?? "")")
                    .font(.caption)
            }
            if !isWriter, !proposal.addableGroups.isEmpty || proposal.latestExpiresAt > choice.expiresAt {
                NavigationLink("Add groups or a later end") {
                    CredentialWidenView(proposal: proposal, choice: choice, change: change)
                }
            }
        } header: {
            Text(isWriter ? "What this client may write" : "What this key may read")
        }
    }
}
