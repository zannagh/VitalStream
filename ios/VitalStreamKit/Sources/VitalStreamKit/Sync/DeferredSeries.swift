import Foundation

/// A heartbeat series or route that Health gave fewer points of than it holds. Nothing of it was uploaded; it is read
/// again after a wait that grows with each failure (a quarter of an hour, doubling, at most a day). Held on this phone
/// only.
public struct DeferredSeries: Equatable, Sendable, Codable {
    public let type: String
    /// HealthKit's own uuid of the series.
    public let uuid: UUID
    public var failures: Int
    public var retryAt: Date

    public init(type: String, uuid: UUID, failures: Int, retryAt: Date) {
        self.type = type
        self.uuid = uuid
        self.failures = failures
        self.retryAt = retryAt
    }

    /// The wait after `failures` failures.
    static func backoff(after failures: Int) -> TimeInterval {
        min(24 * 3600, 900 * pow(2, Double(min(failures, 7))))
    }

    /// This entry after another failed read.
    func failedAgain(now: Date) -> DeferredSeries {
        DeferredSeries(type: type, uuid: uuid, failures: failures + 1, retryAt: now.addingTimeInterval(Self.backoff(after: failures + 1)))
    }
}
