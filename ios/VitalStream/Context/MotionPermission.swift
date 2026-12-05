import CoreMotion
import Foundation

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
        let manager = CMMotionActivityManager()
        await withCheckedContinuation { (continuation: CheckedContinuation<Void, Never>) in
            manager.queryActivityStarting(from: Date().addingTimeInterval(-60), to: Date(), to: .main) { _, _ in
                continuation.resume()
            }
        }
        return status == .authorized
    }
}
