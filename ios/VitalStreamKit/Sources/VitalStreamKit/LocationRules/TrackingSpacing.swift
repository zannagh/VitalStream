import Foundation

/// One point every `seconds` or every `meters`, whichever comes first.
public struct TrackingSpacing: Codable, Equatable, Sendable {
    /// No closer than Detailed: one point every 10 s or 15 m.
    public static let secondsRange = 10...3600
    public static let metersRange = 15...10_000

    public let seconds: Int
    public let meters: Int

    public init(seconds: Int, meters: Int) {
        self.seconds = seconds
        self.meters = meters
    }

    public var isValid: Bool {
        Self.secondsRange.contains(seconds) && Self.metersRange.contains(meters)
    }
}
