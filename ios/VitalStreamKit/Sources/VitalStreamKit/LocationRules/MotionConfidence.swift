import Foundation

/// How sure the motion coprocessor is about a sample.
public enum MotionConfidence: Int, Codable, Sendable, Comparable {
    case low
    case medium
    case high

    public static func < (lhs: MotionConfidence, rhs: MotionConfidence) -> Bool {
        lhs.rawValue < rhs.rawValue
    }
}
