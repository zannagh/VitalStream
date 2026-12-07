import Foundation

/// Reads one quantity type's values that start in a range, for the hourly summaries.
public protocol QuantityDayReading: Sendable {
    func values(of type: String, fromMicros: Int64, beforeMicros: Int64) async throws -> [QuantityValue]
}
