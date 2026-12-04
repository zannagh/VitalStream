import Foundation

/// What should run now.
public enum LocationRulesMode: Equatable, Sendable {
    /// Significant change, visits and the Wi-Fi fix only.
    case batterySaver
    /// An activity session with live location updates.
    case session(SessionPlan)
    /// A session whose points bunched up: the Battery saver sources only, while motion and the stop rules still run.
    case resting
}
