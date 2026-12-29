import SwiftUI

/// The mark of the demo on every screen of it: nothing here is real.
private struct DemoBanner: ViewModifier {
    func body(content: Content) -> some View {
        // A stack, not a safe-area inset: a navigation bar ignores an inset and would be drawn through the banner.
        VStack(spacing: 0) {
            Label("Demo mode: synthetic data, no server", systemImage: "theatermasks.fill")
                .font(.footnote.weight(.semibold))
                .frame(maxWidth: .infinity)
                .padding(.vertical, 6)
                .background { Color.orange.opacity(0.25).ignoresSafeArea(edges: .top) }
                .accessibilityElement(children: .combine)
            content
        }
    }
}

extension View {
    /// Marks a demo screen as made-up data.
    @ViewBuilder
    func demoBanner(isShown: Bool = true) -> some View {
        if isShown {
            modifier(DemoBanner())
        } else {
            self
        }
    }
}
