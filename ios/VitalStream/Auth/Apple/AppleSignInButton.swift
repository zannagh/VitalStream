import AuthenticationServices
import SwiftUI

/// Apple's own "Sign in with Apple" button (black on light, white on dark), full width.
struct AppleSignInButton: UIViewRepresentable {
    let action: () -> Void

    @Environment(\.colorScheme) private var colorScheme

    func makeUIView(context: Context) -> ASAuthorizationAppleIDButton {
        let button = ASAuthorizationAppleIDButton(type: .signIn, style: colorScheme == .dark ? .white : .black)
        button.addTarget(context.coordinator, action: #selector(AppleButtonCoordinator.tapped), for: .touchUpInside)
        return button
    }

    func updateUIView(_ button: ASAuthorizationAppleIDButton, context: Context) {
        context.coordinator.action = action
    }

    func makeCoordinator() -> AppleButtonCoordinator {
        AppleButtonCoordinator(action: action)
    }
}
