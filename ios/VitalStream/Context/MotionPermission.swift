import CoreMotion
import Foundation
import VitalStreamKit

/// Motion & Fitness: asked only when a preset needs it, after the app explained why.
@MainActor
enum MotionPermission {
    static var isAvailable: Bool {
        CMMotionActivityManager.isActivityAvailable()
    }

    static var status: CMAuthorizationStatus {
        CMMotionActivityManager.authorizationStatus()
    }

    /// Brings up the system prompt (a short history query does) and returns whether it was allowed.
    static func request() async -> Bool {
        guard isAvailable else {
            return false
        }
        // The manager is kept until it answers: released early, it never would.
        await HeldUntilAnswered.ask(CMMotionActivityManager()) { manager, answered in
            manager.queryActivityStarting(from: Date().addingTimeInterval(-60), to: Date(), to: .main) { _, _ in
                answered()
            }
        }
        return status == .authorized
    }
}
