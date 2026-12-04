import Foundation

/// Something the app saw. The engine is told the time with each input, so tests drive it with a fake clock.
public enum LocationRulesInput: Sendable {
    /// iOS woke the app. `motionHistory` is the motion of the last minutes, queried on wake.
    case wake(WakeReason, fix: LocationFix?, motionHistory: [MotionSample])
    /// A live motion update, while the app runs.
    case motion(MotionSample)
    /// Live location updates report that the phone stands still.
    case stationary
    /// A location point, with its accuracy and speed.
    case fix(LocationFix)
    case power(PowerState)
    case settings(LocationRuleSettings)
    /// Time passed; send one at the decision's `nextCheck`. Motion counts only up to the last input that brought
    /// motion data, so during a session the app re-sends the current activity (or the history) before a tick.
    case tick
}
