import SwiftUI

/// The sentence of a page that must not be missed. The text keeps the normal colour for contrast; the symbol warns.
struct WarningRow: View {
    let text: String

    var body: some View {
        Label {
            Text(text).fontWeight(.semibold)
        } icon: {
            Image(systemName: "exclamationmark.triangle.fill").foregroundStyle(.orange)
        }
        .accessibilityElement(children: .ignore)
        .accessibilityLabel("Warning: \(text)")
    }
}
