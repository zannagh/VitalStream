import Foundation

/// Recent motion samples, from wake-time history queries and live updates.
public struct MotionHistory: Codable, Equatable, Sendable {
    public static let keep: TimeInterval = 5 * 60

    public private(set) var samples: [MotionSample] = []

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
    }

    /// How long one of `kinds` has been under way without a break up to `now`, counting only time after `floor`.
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
        return max(0, now.timeIntervalSince(max(runStart, floor ?? runStart)))
    }
}
