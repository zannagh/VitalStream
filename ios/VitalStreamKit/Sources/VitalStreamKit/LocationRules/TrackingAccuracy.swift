import Foundation

/// The accuracies a rule can ask for, in meters. `.tenMeters` is the best (fitness) accuracy.
public enum TrackingAccuracy: Int, Codable, Sendable, CaseIterable {
    case tenMeters = 10
    case hundredMeters = 100
    case kilometer = 1000
}
