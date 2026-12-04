import Foundation

/// Session time recorded on one local day.
public struct DailyUsage: Codable, Equatable, Sendable {
    public private(set) var day: LocalDay?
    public private(set) var seconds: TimeInterval = 0

    public init() {}

    /// Seconds used on `day`; zero for any other day.
    public func seconds(on day: LocalDay) -> TimeInterval {
        self.day == day ? seconds : 0
    }

    /// Adds the stretch from `from` to `to`, keeping only the part after the last local midnight when they lie on
    /// different days.
    public mutating func add(from: Date, to: Date, calendar: Calendar) {
        guard to > from else {
            return
        }
        let today = LocalDay(to, calendar: calendar)
        let midnight = calendar.startOfDay(for: to)
        if day != today {
            day = today
            seconds = 0
        }
        seconds += to.timeIntervalSince(max(from, midnight))
    }
}
