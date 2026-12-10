import UIKit

/// Time iOS gives the app to finish a wake after HealthKit's handler or an unlock (`beginBackgroundTask`), given back
/// exactly once: when the wake ends or when the time runs out, whichever is first.
@MainActor
final class BackgroundTimeHold {
    private var id: UIBackgroundTaskIdentifier = .invalid

    /// The `SyncWakes.HoldTime` of the real system.
    static func hold(onExpiry: @escaping @MainActor () -> Void) -> @MainActor () -> Void {
        let hold = BackgroundTimeHold()
        hold.id = UIApplication.shared.beginBackgroundTask(withName: "VitalStream sync wake") {
            MainActor.assumeIsolated {
                onExpiry()
                hold.end()
            }
        }
        return { hold.end() }
    }

    private func end() {
        guard id != .invalid else {
            return
        }
        UIApplication.shared.endBackgroundTask(id)
        id = .invalid
    }
}
