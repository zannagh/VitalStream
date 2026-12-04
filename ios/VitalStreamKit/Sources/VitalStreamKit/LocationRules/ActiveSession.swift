import Foundation

/// A running activity session.
public struct ActiveSession: Codable, Equatable, Sendable {
    public static let maxDuration: TimeInterval = 3 * 3600

    public let start: Date
    /// The last moment motion of a rule's kind was seen; the no-motion stop counts from here.
    public var lastMotion: Date
    /// Usage is counted up to here.
    public var countedUntil: Date
    public var spacing = SpacingAdapter()

    public init(start: Date) {
        self.start = start
        lastMotion = start
        countedUntil = start
    }
}
