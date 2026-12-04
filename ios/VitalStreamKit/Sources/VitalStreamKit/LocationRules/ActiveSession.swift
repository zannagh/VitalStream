import Foundation

/// A running activity session.
public struct ActiveSession: Codable, Equatable, Sendable {
    public static let maxDuration: TimeInterval = 3 * 3600

    public private(set) var start: Date
    /// The last moment motion of a rule's kind was seen; the no-motion stop counts from here.
    public var lastMotion: Date
    /// Usage is counted up to here.
    public var countedUntil: Date
    /// Since when every fix has been slower than walking; nil while moving.
    public var slowSince: Date?
    public var spacing = SpacingAdapter()

    public init(start: Date) {
        self.start = start
        lastMotion = start
        countedUntil = start
    }

    public init(from decoder: any Decoder) throws {
        let values = try decoder.container(keyedBy: CodingKeys.self)
        start = try values.decode(Date.self, forKey: .start)
        lastMotion = try values.decode(Date.self, forKey: .lastMotion)
        countedUntil = try values.decode(Date.self, forKey: .countedUntil)
        slowSince = try values.decodeIfPresent(Date.self, forKey: .slowSince)
        spacing = try values.decode(SpacingAdapter.self, forKey: .spacing)
        guard countedUntil >= start, lastMotion >= start else {
            throw DecodingError.dataCorruptedError(forKey: .countedUntil, in: values, debugDescription: "Before the start")
        }
    }

    /// Moves every moment that lies after `now` back to `now`.
    mutating func clamp(to now: Date) {
        start = min(start, now)
        lastMotion = min(lastMotion, now)
        countedUntil = min(countedUntil, now)
        slowSince = slowSince.map { min($0, now) }
    }
}
