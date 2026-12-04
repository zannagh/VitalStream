import Foundation

/// What the motion coprocessor reported for a stretch of time.
public enum MotionKind: String, Codable, Sendable, CaseIterable {
    case stationary
    case walking
    case running
    case cycling
    case driving
    case unknown

    /// The movement this is, or nil while standing still or unsure.
    public var activity: ActivityKind? {
        switch self {
        case .walking: .walking
        case .running: .running
        case .cycling: .cycling
        case .driving: .driving
        case .stationary, .unknown: nil
        }
    }
}
