import Foundation

/// A kind of movement a rule can react to. Driving counts only when a custom rule lists it.
public enum ActivityKind: String, Codable, Sendable, CaseIterable {
    case walking
    case running
    case cycling
    case driving
}
