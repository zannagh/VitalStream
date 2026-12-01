import Foundation

/// What this app run saw of one type: samples the server acknowledged, whether each window came back empty, and the
/// last error. Kept in memory only, like `LastSeenLog`: which types a person has data for is health information.
public struct TypeProgress: Equatable, Sendable {
    public var acknowledged = 0
    public var recentCaughtUp = false
    public var historyCaughtUp = false
    public var lastError: String?

    public init() {}

    public var isCaughtUp: Bool {
        recentCaughtUp && historyCaughtUp
    }
}
