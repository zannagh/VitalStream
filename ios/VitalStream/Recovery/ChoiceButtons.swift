import SwiftUI

/// The two answers at the end of a page that asks for a decision: a large one and a plain one below it.
struct ChoiceButtons: View {
    let main: String
    let other: String
    var otherRole: ButtonRole?
    let isWorking: Bool
    let onMain: () -> Void
    let onOther: () -> Void

    var body: some View {
        Section {
            VStack(spacing: 8) {
                Button(action: onMain) {
                    Text(main).frame(maxWidth: .infinity)
                }
                .buttonStyle(.borderedProminent)
                Button(role: otherRole, action: onOther) {
                    Text(other).frame(maxWidth: .infinity, minHeight: 44)
                }
                .buttonStyle(.borderless)
            }
            .controlSize(.large)
            .disabled(isWorking)
            .listRowBackground(Color.clear)
            .listRowInsets(EdgeInsets())
        }
    }
}
