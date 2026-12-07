import Foundation

/// Sums up one quantity type's values of one UTC day by UTC hour: count, minimum, maximum and mean of the values that
/// start in the hour. A value that is not finite is left out. The mean runs as it goes, so it stays finite however large
/// the values, and is kept between minimum and maximum, as readers require.
enum HourlySummarizer {
    static let hourMicros: Int64 = 3_600_000_000
    static let dayMicros: Int64 = 24 * hourMicros

    static func hours(of values: [QuantityValue], dayStart: Int64) -> [HourlySummaryHour] {
        var hours: [Int64: (count: Int, min: Double, max: Double, mean: Double)] = [:]
        for value in values where value.value.isFinite && value.startMicros >= dayStart && value.startMicros < dayStart + dayMicros {
            let hour = dayStart + (value.startMicros - dayStart) / hourMicros * hourMicros
            guard let sum = hours[hour] else {
                hours[hour] = (1, value.value, value.value, value.value)
                continue
            }
            let count = sum.count + 1
            let mean = sum.mean + (value.value - sum.mean) / Double(count)
            hours[hour] = (count, Swift.min(sum.min, value.value), Swift.max(sum.max, value.value), mean)
        }
        return hours.keys.sorted().compactMap { hour in
            hours[hour].map { sum in
                HourlySummaryHour(
                    startMicros: hour, count: sum.count, min: sum.min, max: sum.max,
                    mean: Swift.min(Swift.max(sum.mean, sum.min), sum.max))
            }
        }
    }
}
