import SwiftUI

/// A small status label: a symbol and a word, so the state never rests on colour alone. The text stays in the primary
/// colour, which keeps its contrast on the tinted background in light and dark mode; only the symbol is tinted.
struct StatusChip: View {
    let text: String
    let symbol: String
    let tint: Color

    var body: some View {
        Label {
            Text(text)
                .font(.subheadline.weight(.semibold))
                .foregroundStyle(.primary)
        } icon: {
            Image(systemName: symbol)
                .foregroundStyle(tint)
                .imageScale(.small)
        }
        .padding(.vertical, 5)
        .padding(.horizontal, 12)
        .background(tint.opacity(0.16), in: .capsule)
        .fixedSize()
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
