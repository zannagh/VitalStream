import SwiftUI
import UIKit

/// Shows the lock in a window of its own, above everything the app presents (sheets, alerts, the keyboard), and covers
/// the app the moment it resigns active, so the app switcher's snapshot shows no content.
@MainActor
final class LockWindowPresenter {
    private let lock: AppLock
    private var window: UIWindow?

    init(lock: AppLock) {
        self.lock = lock
        let center = NotificationCenter.default
        // The presenter lives as long as the app, so the observers are never removed.
        center.addObserver(forName: UIApplication.willResignActiveNotification, object: nil, queue: .main) { [weak self] _ in
            MainActor.assumeIsolated { self?.activity(false) }
        }
        center.addObserver(forName: UIApplication.didBecomeActiveNotification, object: nil, queue: .main) { [weak self] _ in
            MainActor.assumeIsolated { self?.activity(true) }
        }
    }

    func refresh() {
        if lock.showsCover {
            show()
        } else {
            hide()
        }
    }

    private func activity(_ active: Bool) {
        lock.setActive(active)
        refresh()
    }

    private func show() {
        guard window == nil, let scene = Self.scene else {
            return
        }
        UIApplication.shared.sendAction(#selector(UIResponder.resignFirstResponder), to: nil, from: nil, for: nil)
        let cover = UIWindow(windowScene: scene)
        cover.windowLevel = UIWindow.Level.alert + 1
        let host = UIHostingController(rootView: AppLockView(lock: lock))
        host.view.backgroundColor = .clear
        cover.rootViewController = host
        cover.isHidden = false
        window = cover
    }

    private func hide() {
        window?.isHidden = true
        window = nil
    }

    private static var scene: UIWindowScene? {
        let scenes = UIApplication.shared.connectedScenes.compactMap { $0 as? UIWindowScene }
        return scenes.first { $0.activationState == .foregroundActive } ?? scenes.first
    }
}
