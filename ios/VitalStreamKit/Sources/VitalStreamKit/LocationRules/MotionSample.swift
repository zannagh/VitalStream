import Foundation

/// One motion activity. It lasts from `start` until the next sample starts.
public struct MotionSample: Codable, Equatable, Sendable {
    public let kind: MotionKind
    public let confidence: MotionConfidence
    public let start: Date

    public init(kind: MotionKind, confidence: MotionConfidence, start: Date) {
        self.kind = kind
        self.confidence = confidence
        self.start = start
    }

    /// Movement of one of `kinds` at medium confidence or better.
    public func counts(for kinds: Set<ActivityKind>) -> Bool {
        guard let activity = kind.activity, confidence >= .medium else {
            return false
        }
        return kinds.contains(activity)
    }
}
