import SwiftUI
import UIKit

/// Puts the lock in a window of its own above everything the app shows (sheets, alerts, the keyboard), and raises it
/// as soon as the app resigns active, so the app switcher's snapshot holds nothing of the app.
@MainActor
final class LockWindowPresenter {
    private let lock: AppLock
    private var cover: UIWindow?

    init(lock: AppLock) {
        self.lock = lock
        // The presenter lives as long as the app, so these observers stay registered.
        observe(UIApplication.willResignActiveNotification, active: false)
        observe(UIApplication.didBecomeActiveNotification, active: true)
    }

    /// Shows or removes the cover to match the lock.
    func refresh() {
        guard lock.showsCover else {
            cover?.isHidden = true
            cover = nil
            return
        }
        guard cover == nil, let scene = Self.currentScene() else {
            return
        }
        // A keyboard would stay above a normal window; it goes first.
        UIApplication.shared.sendAction(#selector(UIResponder.resignFirstResponder), to: nil, from: nil, for: nil)
        let window = UIWindow(windowScene: scene)
        window.windowLevel = .alert + 1
        let content = UIHostingController(rootView: AppLockView(lock: lock))
        content.view.backgroundColor = .clear
        window.rootViewController = content
        window.isHidden = false
        cover = window
    }

    private func observe(_ name: Notification.Name, active: Bool) {
        NotificationCenter.default.addObserver(forName: name, object: nil, queue: .main) { [weak self] _ in
            MainActor.assumeIsolated {
                guard let self else {
                    return
                }
                self.lock.setActive(active)
                self.refresh()
            }
        }
    }

    private static func currentScene() -> UIWindowScene? {
        let scenes = UIApplication.shared.connectedScenes.compactMap { $0 as? UIWindowScene }
        return scenes.first { $0.activationState == .foregroundActive } ?? scenes.first
    }
}
