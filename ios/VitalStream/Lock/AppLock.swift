import Foundation
import Observation
import SwiftUI
import VitalStreamKit

/// App Lock. When it is on, the app opens locked and locks again after more than a minute in the background
/// (`AwayTimer`); while locked, and while the app is not active, nothing of it shows. It guards the screen only: every
/// write of a sensitive type still asks for Face ID by itself.
@MainActor
@Observable
final class AppLock {
    /// The stored on/off setting's key, unchanged since the first version.
    private static let settingKey = "appLock"

    private(set) var isArmed: Bool
    private(set) var isLocked: Bool
    private(set) var isChecking = false
    /// False from resigning active (the app switcher, Control Center, a call) until active again.
    private(set) var isActive = true
    /// Why the last attempt to unlock, or to switch the lock, did not go through.
    private(set) var failure: String?

    @ObservationIgnored private let owner: any OwnerAuthenticating
    @ObservationIgnored private let settings: UserDefaults
    @ObservationIgnored private var away = AwayTimer()

    init(owner: any OwnerAuthenticating, defaults: UserDefaults = .standard) {
        self.owner = owner
        settings = defaults
        let armed = defaults.bool(forKey: Self.settingKey)
        isArmed = armed
        isLocked = armed
    }

    /// The cover is up while locked, and while an armed app is not active, so the app switcher shows nothing of it.
    var showsCover: Bool {
        isLocked || (isArmed && !isActive)
    }

    func setActive(_ active: Bool) {
        isActive = active
    }

    /// Switches the lock after Face ID or the passcode, so nobody else can turn it off.
    func setEnabled(_ on: Bool) async {
        guard on != isArmed else {
            return
        }
        guard await confirm(on ? "Turn on App Lock." : "Turn off App Lock.", otherwise: "Face ID or the passcode did not confirm it.") else {
            return
        }
        settings.set(on, forKey: Self.settingKey)
        isArmed = on
        isLocked = false
    }

    func unlock() async {
        guard isLocked else {
            return
        }
        if await confirm("Unlock VitalStream.", otherwise: "Face ID or the passcode did not unlock the app.") {
            isLocked = false
        }
    }

    func lock() {
        isLocked = isLocked || isArmed
    }

    /// Locks when the app comes back after long enough in the background.
    func scenePhaseChanged(_ phase: ScenePhase, now: Date = .now) {
        switch phase {
        case .background:
            away.wentToBackground(at: now)
        case .active:
            if away.cameBack(at: now) {
                lock()
            }
        default:
            break
        }
    }

    // One owner check at a time; `failure` says when it did not pass.
    private func confirm(_ reason: String, otherwise refusal: String) async -> Bool {
        guard !isChecking else {
            return false
        }
        isChecking = true
        defer { isChecking = false }
        let confirmed = await owner.authenticate(reason: reason)
        failure = confirmed ? nil : refusal
        return confirmed
    }
}
