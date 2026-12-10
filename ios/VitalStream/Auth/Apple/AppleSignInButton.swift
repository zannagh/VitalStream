import AuthenticationServices
import SwiftUI

/// Apple's "Sign in with Apple" button, in the style that contrasts with the background (white in dark mode, black in
/// light mode).
struct AppleSignInButton: UIViewRepresentable {
    let action: () -> Void

    @Environment(\.colorScheme) private var colorScheme

    func makeCoordinator() -> AppleButtonCoordinator {
        AppleButtonCoordinator(onTap: action)
    }

    func makeUIView(context: Context) -> ASAuthorizationAppleIDButton {
        let style: ASAuthorizationAppleIDButton.Style = colorScheme == .dark ? .white : .black
        let button = ASAuthorizationAppleIDButton(type: .signIn, style: style)
        button.addTarget(context.coordinator, action: #selector(AppleButtonCoordinator.buttonTapped), for: .touchUpInside)
        return button
    }

    func updateUIView(_ button: ASAuthorizationAppleIDButton, context: Context) {
        context.coordinator.onTap = action
    }
}
