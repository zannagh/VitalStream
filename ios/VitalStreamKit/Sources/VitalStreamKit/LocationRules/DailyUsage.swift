import Foundation

/// High-accuracy session time recorded on one local day; one budget for all presets.
public struct DailyUsage: Codable, Equatable, Sendable {
    /// More than any day holds; a stored value outside 0...this is refused.
    static let maxSeconds: TimeInterval = 25 * 3600

    public private(set) var day: LocalDay?
    public private(set) var seconds: TimeInterval = 0

    public init() {}

    public init(from decoder: any Decoder) throws {
        let values = try decoder.container(keyedBy: CodingKeys.self)
        day = try values.decodeIfPresent(LocalDay.self, forKey: .day)
        seconds = try values.decode(TimeInterval.self, forKey: .seconds)
        guard (0...Self.maxSeconds).contains(seconds) else {
            throw DecodingError.dataCorruptedError(forKey: .seconds, in: values, debugDescription: "Out of range")
        }
    }

    /// Seconds used on `day`. A day before the counted one (after flying west) still counts as the counted day, so
    /// a time zone change does not give a fresh cap.
    public func seconds(on day: LocalDay) -> TimeInterval {
        guard let counted = self.day, counted >= day else {
            return 0
        }
        return seconds
    }

    /// Adds the stretch from `from` to `to`, keeping only the part after the last local midnight when `to` lies on
    /// a later day than the one counted.
    public mutating func add(from: Date, to: Date, calendar: Calendar) {
        guard to > from else {
            return
        }
        let today = LocalDay(to, calendar: calendar)
        var start = from
        if day.map({ today > $0 }) ?? true {
            day = today
            seconds = 0
            start = max(from, calendar.startOfDay(for: to))
        }
        seconds += to.timeIntervalSince(start)
    }
}
