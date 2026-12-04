import Foundation

/// A calendar day in the phone's time zone; caps reset when it changes.
public struct LocalDay: Codable, Hashable, Comparable, Sendable {
    public let year: Int
    public let month: Int
    public let day: Int

    public init(_ date: Date, calendar: Calendar) {
        let parts = calendar.dateComponents([.year, .month, .day], from: date)
        year = parts.year ?? 0
        month = parts.month ?? 0
        day = parts.day ?? 0
    }

    public static func < (lhs: LocalDay, rhs: LocalDay) -> Bool {
        (lhs.year, lhs.month, lhs.day) < (rhs.year, rhs.month, rhs.day)
    }

    /// The first moment of the day after the one holding `date`: 23 or 25 hours later on DST days, and not always
    /// 00:00 where the clock skips midnight.
    public static func nextStart(after date: Date, calendar: Calendar) -> Date {
        let start = calendar.startOfDay(for: date)
        let noon = calendar.date(byAdding: .hour, value: 36, to: start) ?? start.addingTimeInterval(36 * 3600)
        return calendar.startOfDay(for: noon)
    }
}
