import Foundation

/// When the app has been away long enough to lock again. It counts from the moment the app went to the background
/// and judges at the moment it is active again; anything in between (inactive, the app switcher) is not "away".
public struct AwayTimer: Equatable, Sendable {
    /// How long the app may be in the background before it locks: one minute.
    public static let limit: TimeInterval = 60

    private var leftAt: Date?

    public init() {}

    public mutating func wentToBackground(at time: Date) {
        leftAt = time
    }

    /// True when the app was in the background for more than `limit`. Starts counting afresh either way.
    public mutating func cameBack(at time: Date) -> Bool {
        defer { leftAt = nil }
        guard let leftAt else {
            return false
        }
        return time.timeIntervalSince(leftAt) > Self.limit
    }
}
