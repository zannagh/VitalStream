import AuthenticationServices
import UIKit

/// The window the system's sheets are shown over.
@MainActor
enum PresentationAnchor {
    static var current: ASPresentationAnchor {
        let scenes = UIApplication.shared.connectedScenes.compactMap { $0 as? UIWindowScene }
        let windows = scenes.flatMap(\.windows)
        return windows.first(where: \.isKeyWindow) ?? windows.first ?? ASPresentationAnchor()
    }
}
