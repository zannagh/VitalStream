import SwiftUI

/// A small status label: a symbol and a word, so the state never rests on colour alone. The text stays in the primary
/// colour, which keeps its contrast on the tinted background in light and dark mode; only the symbol is tinted.
struct StatusChip: View {
    let text: String
    let symbol: String
    let tint: Color

    @ScaledMetric(relativeTo: .subheadline) private var verticalPadding = 4
    @ScaledMetric(relativeTo: .subheadline) private var horizontalPadding = 10

    // An HStack of an Image and a Text rather than a Label: inside a List or Form row a Label takes the row's own
    // label style and gives its icon a row-sized slot, which drew the capsule much taller than its text. The text
    // wraps at the largest sizes; the height is the content's height and the width gives way to the row, so nothing clips.
    var body: some View {
        HStack(spacing: 6) {
            Image(systemName: symbol)
                .font(.footnote.weight(.semibold))
                .foregroundStyle(tint)
                .accessibilityHidden(true)
            Text(text)
                .font(.subheadline.weight(.semibold))
                .foregroundStyle(.primary)
                .multilineTextAlignment(.leading)
        }
        .padding(.vertical, verticalPadding)
        .padding(.horizontal, horizontalPadding)
        .background(tint.opacity(0.16), in: .capsule)
        .fixedSize(horizontal: false, vertical: true)
        .accessibilityElement(children: .combine)
    }
}

#Preview("Chips") {
    VStack(alignment: .leading, spacing: 12) {
        StatusChip(text: "Up to date", symbol: "checkmark.circle.fill", tint: .green)
        StatusChip(text: "Syncing", symbol: "arrow.triangle.2.circlepath", tint: .blue)
        StatusChip(text: "Waiting", symbol: "clock.fill", tint: .orange)
        StatusChip(text: "Sync stopped", symbol: "exclamationmark.octagon.fill", tint: .red)
    }
    .padding()
}
