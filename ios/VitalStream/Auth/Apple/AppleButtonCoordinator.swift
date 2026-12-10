import Foundation

/// The target of the Apple button's touch event; it calls whatever action the SwiftUI view currently has.
final class AppleButtonCoordinator: NSObject {
    var onTap: () -> Void

    init(onTap: @escaping () -> Void) {
        self.onTap = onTap
    }

    @objc func buttonTapped() {
        onTap()
    }
}
