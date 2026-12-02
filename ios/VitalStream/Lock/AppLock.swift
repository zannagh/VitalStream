import Foundation
import Observation
import SwiftUI
import VitalStreamKit

/// The App Lock: when it is on the app opens locked, and locks again when it comes back to the foreground after more
/// than `timeout` seconds away. Nothing of the app shows while it is locked. Adapted from the sibling app, without its
/// Keychain tie: here the lock covers the screen, and every restricted write still asks Face ID by itself.
@MainActor
@Observable
final class AppLock {
    static let timeout: TimeInterval = 60
    private static let defaultsKey = "appLock"

    private(set) var isArmed: Bool
    private(set) var isLocked: Bool
    private(set) var isChecking = false
    /// False from the moment the app resigns active (app switcher, Control Center, a call) until it is active again.
    private(set) var isActive = true
    /// Why the last attempt did not unlock or turn on.
    private(set) var failure: String?

    @ObservationIgnored private let owner: any OwnerAuthenticating
    @ObservationIgnored private let defaults: UserDefaults
    @ObservationIgnored private var backgroundedAt: Date?

    init(owner: any OwnerAuthenticating, defaults: UserDefaults = .standard) {
        self.owner = owner
        self.defaults = defaults
        let armed = defaults.bool(forKey: Self.defaultsKey)
        isArmed = armed
        isLocked = armed
    }

    /// Whether the cover shows: while locked, and while the app is not active (so the app switcher shows no content).
    var showsCover: Bool {
        isLocked || (isArmed && !isActive)
    }

    func setActive(_ active: Bool) {
        isActive = active
    }

    /// Turns the lock on or off after Face ID or the passcode, so a stranger cannot switch it off.
    func setEnabled(_ on: Bool) async {
        guard on != isArmed, !isChecking else {
            return
        }
        isChecking = true
        defer { isChecking = false }
        guard await owner.authenticate(reason: on ? "Turn on App Lock." : "Turn off App Lock.") else {
            failure = "Face ID or the passcode did not confirm it."
            return
        }
        failure = nil
        defaults.set(on, forKey: Self.defaultsKey)
        isArmed = on
        isLocked = false
    }

    func unlock() async {
        guard isLocked, !isChecking else {
            return
        }
        isChecking = true
        defer { isChecking = false }
        if await owner.authenticate(reason: "Unlock VitalStream.") {
            failure = nil
            isLocked = false
        } else {
            failure = "Face ID or the passcode did not unlock the app."
        }
    }

    func lock() {
        if isArmed {
            isLocked = true
        }
    }

    /// The app went to the background or came back: locks after a long enough time away.
    func scenePhaseChanged(_ phase: ScenePhase, now: Date = .now) {
        switch phase {
        case .background:
            backgroundedAt = now
        case .active:
            if let left = backgroundedAt, now.timeIntervalSince(left) > Self.timeout {
                lock()
            }
            backgroundedAt = nil
        default:
            break
        }
    }
}
