import Foundation

/// Recent motion samples, from wake-time history queries and live updates.
public struct MotionHistory: Codable, Equatable, Sendable {
    public static let keep: TimeInterval = 5 * 60

    public private(set) var samples: [MotionSample] = []
    /// When the last input brought motion data. The latest sample counts as under way only up to here, so a late
    /// tick does not count the gap as walking.
    public private(set) var reportedAt: Date?

    public init() {}

    /// Adds samples, keeps them in order of start (a later report for the same start wins), and drops those that
    /// ended before the last `keep` seconds.
    public mutating func merge(_ new: [MotionSample], at now: Date) {
        var byStart: [Date: MotionSample] = [:]
        for sample in samples + new {
            byStart[sample.start] = sample
        }
        let sorted = byStart.values.sorted { $0.start < $1.start }
        let cutoff = now.addingTimeInterval(-Self.keep)
        let firstKept = sorted.lastIndex { $0.start <= cutoff } ?? 0
        samples = Array(sorted[firstKept...])
        reportedAt = now
    }

    /// After the clock went back, the last report may not lie in the future.
    mutating func clamp(to now: Date) {
        reportedAt = reportedAt.map { min($0, now) }
    }

    /// The last moment one of `kinds` was under way at any confidence: the last report while it still is, otherwise the start
    /// of the sample that ended it. Nil when the kept samples show none.
    public func lastMotion(of kinds: Set<ActivityKind>, at now: Date) -> Date? {
        var end = min(now, reportedAt ?? now)
        for sample in samples.reversed() where sample.start <= now {
            if let activity = sample.kind.activity, kinds.contains(activity) {
                return end
            }
            end = sample.start
        }
        return nil
    }

    /// How long one of `kinds` has been under way without a break up to `now` (at most up to the last report), counting only time after `floor`.
    public func activeDuration(of kinds: Set<ActivityKind>, at now: Date, since floor: Date?) -> TimeInterval {
        var runStart: Date?
        for sample in samples.reversed() where sample.start <= now {
            guard sample.counts(for: kinds) else {
                break
            }
            runStart = sample.start
        }
        guard let runStart else {
            return 0
        }
        let end = min(now, reportedAt ?? now)
        return max(0, end.timeIntervalSince(max(runStart, floor ?? runStart)))
    }
}
