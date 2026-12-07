import SwiftUI
import VitalStreamKit

/// The separate screen for granting more than before: groups the key asks for that this iPhone did not grant, and an end
/// up to the key's own expiry. Nothing is added until the owner ticks it here.
struct CredentialWidenView: View {
    let proposal: CredentialGrantProposal
    let choice: CredentialGrantChoice
    let change: (CredentialGrantChoice) -> Void

    @Environment(\.dismiss) private var dismiss
    @State private var added: Set<String> = []
    @State private var end = Date()

    var body: some View {
        Form {
            if !proposal.addableGroups.isEmpty {
                Section("Also let it read") {
                    ForEach(proposal.addableGroups, id: \.self) { group in
                        Toggle(group, isOn: Binding(get: { added.contains(group) }, set: { on in
                            if on { added.insert(group) } else { added.remove(group) }
                        }))
                    }
                }
            }
            Section("Until") {
                DatePicker("End", selection: $end, in: Date()...proposal.latestExpiresAt, displayedComponents: .date)
            }
            Button("Use these") {
                change(CredentialGrantChoice(groups: (Set(choice.groups).union(added)).sorted(), expiresAt: end, widened: true))
                dismiss()
            }
        }
        .navigationTitle("Grant more")
        .onAppear { end = min(max(choice.expiresAt, Date()), proposal.latestExpiresAt) }
    }
}
