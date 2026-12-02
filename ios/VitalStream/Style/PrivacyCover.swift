import SwiftUI

/// Hides a screen's health information while the app is not in the foreground. The app switcher's snapshot is taken
/// when the app leaves the foreground: it shows none of this.
private struct PrivacyCover: ViewModifier {
    @Environment(\.scenePhase) private var scenePhase

    func body(content: Content) -> some View {
        content
            .redacted(reason: scenePhase == .active ? [] : .privacy)
            .overlay {
                if scenePhase != .active {
                    Rectangle().fill(.background).ignoresSafeArea()
                }
            }
    }
}

extension View {
    /// Covers this view with a blank screen whenever the app is not active.
    func privacyCover() -> some View {
        modifier(PrivacyCover())
    }
}
