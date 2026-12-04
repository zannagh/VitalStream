import Foundation

/// How a running session records: the accuracy to ask for and the spacing between points.
public struct SessionPlan: Codable, Equatable, Sendable {
    public let accuracy: TrackingAccuracy
    public let spacing: TrackingSpacing

    public init(accuracy: TrackingAccuracy, spacing: TrackingSpacing) {
        self.accuracy = accuracy
        self.spacing = spacing
    }
}
