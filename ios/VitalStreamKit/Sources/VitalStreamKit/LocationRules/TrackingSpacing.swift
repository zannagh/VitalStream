import Foundation

/// One point every `seconds` or every `meters`, whichever comes first.
public struct TrackingSpacing: Codable, Equatable, Sendable {
    public static let secondsRange = 1...3600
    public static let metersRange = 1...10_000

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
