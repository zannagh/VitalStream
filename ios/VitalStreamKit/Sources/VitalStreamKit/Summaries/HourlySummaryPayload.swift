import Foundation

/// The hours of one quantity type on one UTC day, for `kind == .hourlySummary` (docs/web-reading.md): only hours with
/// samples, in time order, every value in `unit`, the unit raw samples of the type carry.
public struct HourlySummaryPayload: Equatable, Sendable, Codable {
    public var type: String
    public var unit: String
    public var hours: [HourlySummaryHour]

    public init(type: String, unit: String, hours: [HourlySummaryHour]) {
        self.type = type
        self.unit = unit
        self.hours = hours
    }
}
