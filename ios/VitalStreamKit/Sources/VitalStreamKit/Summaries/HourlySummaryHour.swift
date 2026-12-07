import Foundation

/// One UTC hour of a summary: `[hourStartUs, count, min, max, mean]` in the payload, as the shared fixture
/// `test/vectors/vs1/hourly-summary.json` writes it.
public struct HourlySummaryHour: Equatable, Sendable, Codable {
    public let startMicros: Int64
    public let count: Int
    public let min: Double
    public let max: Double
    public let mean: Double

    public init(startMicros: Int64, count: Int, min: Double, max: Double, mean: Double) {
        self.startMicros = startMicros
        self.count = count
        self.min = min
        self.max = max
        self.mean = mean
    }

    public init(from decoder: any Decoder) throws {
        var row = try decoder.unkeyedContainer()
        startMicros = try row.decode(Int64.self)
        count = try row.decode(Int.self)
        min = try row.decode(Double.self)
        max = try row.decode(Double.self)
        mean = try row.decode(Double.self)
    }

    public func encode(to encoder: any Encoder) throws {
        var row = encoder.unkeyedContainer()
        try row.encode(startMicros)
        try row.encode(count)
        try row.encode(min)
        try row.encode(max)
        try row.encode(mean)
    }
}
