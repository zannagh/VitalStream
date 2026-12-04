import SwiftUI
import VitalStreamKit

/// One item, with everything that would be written, and the owner's two answers.
struct WriteDetailView: View {
    let write: VerifiedWrite
    let queue: WriteQueue

    @Environment(\.dismiss) private var dismiss

    var body: some View {
        let description = WriteDescription(write: write)
        Form {
            Section("Will be written to Apple Health") {
                LabeledContent("Type", value: description.typeName)
                if let value = description.valueText {
                    LabeledContent("Value", value: value)
                }
                if let cycle = description.cycleText {
                    LabeledContent("Cycle", value: cycle)
                }
                if let time = description.timeText {
                    LabeledContent("Time", value: time)
                }
                if case .delete = write.action {
                    Text("Removes an entry this app wrote earlier for the same app.")
                }
                LabeledContent("Asked by", value: write.consumer)
            }
            Section {
                Text(description.tierText)
                Text("Valid until \(description.expiryText).")
            } footer: {
                Text("This iPhone checked the item's signature, its type, value and time before showing it.")
            }
            if let failure = queue.failure {
                Section { Text(failure).foregroundStyle(.red) }
            }
            Section {
                Button(write.needsOwnerAuthentication ? "Confirm with Face ID" : "Confirm") {
                    Task {
                        await queue.confirm(write.id)
                        if !queue.pending.contains(where: { $0.id == write.id }) {
                            dismiss()
                        }
                    }
                }
                .disabled(queue.isWorking)
                Button("Decline", role: .destructive) {
                    Task {
                        await queue.decline(write.id)
                        dismiss()
                    }
                }
                .disabled(queue.isWorking)
            }
        }
        .privacyCover()
        .navigationTitle(description.headline)
        .navigationBarTitleDisplayMode(.inline)
    }
}
