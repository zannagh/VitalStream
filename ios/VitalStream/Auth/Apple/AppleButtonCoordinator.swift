import Foundation

/// Forwards the Apple button's tap.
final class AppleButtonCoordinator: NSObject {
    var action: () -> Void

    init(action: @escaping () -> Void) {
        self.action = action
    }

    @objc func tapped() {
        action()
    }
}
