import SwiftUI

/// The mark of the demo on every screen of it: nothing here is real.
private struct DemoBanner: ViewModifier {
    func body(content: Content) -> some View {
        content.safeAreaInset(edge: .top, spacing: 0) {
            Label("Demo mode: synthetic data, no server", systemImage: "theatermasks.fill")
                .font(.footnote.weight(.semibold))
                .frame(maxWidth: .infinity)
                .padding(.vertical, 6)
                .background(.orange.opacity(0.25))
                .accessibilityElement(children: .combine)
        }
    }
}

extension View {
    /// Marks a demo screen as made-up data.
    func demoBanner() -> some View {
        modifier(DemoBanner())
    }
}
