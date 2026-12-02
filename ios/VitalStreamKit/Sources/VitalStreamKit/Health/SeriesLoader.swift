import Foundation

/// Reads a series' points until HealthKit has given as many as the series holds. A short read is a transient state (a
/// series still being written, a store that answered early), never something to upload as the series.
enum SeriesLoader {
    static let attempts = 3

    /// What a read returned: the points kept, and how many HealthKit delivered before any were dropped.
    struct Read: Sendable {
        let points: [[Double]]
        let delivered: Int
    }

    /// The points of a series that `count` says has that many; at most `cap` of them are wanted. Throws
    /// `SyncStop.healthIncomplete` when still short after `attempts` reads, and anything the read throws (a
    /// cancellation included) at once.
    static func load(
        count: Int, cap: Int, pause: Duration = .milliseconds(500), read: () async throws -> Read
    ) async throws -> [[Double]] {
        let wanted = min(count, cap)
        for attempt in 1...attempts {
            try Task.checkCancellation()
            let result: Read
            do {
                result = try await read()
            } catch SyncStop.healthTimedOut {
                // Another try would most likely wait as long again: the series is deferred like a short one.
                throw SyncStop.healthIncomplete
            }
            if result.delivered >= wanted {
                return result.points
            }
            if attempt < attempts {
                try await Task.sleep(for: pause)
            }
        }
        throw SyncStop.healthIncomplete
    }
}
