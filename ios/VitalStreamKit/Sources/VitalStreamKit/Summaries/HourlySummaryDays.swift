import Foundation

/// Which UTC days a group's summaries are written for. A day is written once it ended 48 hours ago, and never again:
/// samples that reach the phone later stay out of it. Summaries reach a year back, as far as a browser charts them.
enum HourlySummaryDays {
    static let settleMicros: Int64 = 48 * HourlySummarizer.hourMicros
    static let reachDays: Int64 = 366
    /// Days written per group and sync, so a first run's year comes over several syncs.
    static let perRun = 14

    /// The UTC days, as their starts, due after `next` (the first day not yet written; nil before the first).
    static func due(next: Int64?, nowMicros: Int64) -> [Int64] {
        let day = HourlySummarizer.dayMicros
        let today = nowMicros >= 0 ? nowMicros / day * day : (nowMicros - day + 1) / day * day
        var start = Swift.max(next ?? Int64.min, today - reachDays * day)
        var days: [Int64] = []
        while days.count < perRun, start + day + settleMicros <= nowMicros {
            days.append(start)
            start += day
        }
        return days
    }
}
