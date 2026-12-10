import SwiftUI

/// The two groups of the recovery code the owner types back from what they wrote down, before the phone signs anything.
struct RecoveryTypeBackSection: View {
    /// The groups asked for, numbered 1 to 8.
    let groups: [Int]
    @Binding var typed: [Int: String]

    var body: some View {
        Section("Type back from what you wrote down") {
            ForEach(groups, id: \.self) { number in
                TextField("Group \(number) of 8", text: binding(number))
                    .textInputAutocapitalization(.characters)
                    .autocorrectionDisabled()
                    .font(.body.monospaced())
            }
        }
    }

    /// Whether every asked group has text.
    static func isFilled(_ typed: [Int: String], groups: [Int]) -> Bool {
        typed.values.filter { !$0.isEmpty }.count >= groups.count
    }

    private func binding(_ number: Int) -> Binding<String> {
        Binding(get: { typed[number] ?? "" }, set: { typed[number] = $0 })
    }
}
