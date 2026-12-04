import Foundation

/// Why iOS woke the app. Motion data cannot wake it; location does.
public enum WakeReason: String, Codable, Sendable {
    case regionExit
    case visitDeparture
    case significantChange
}
