import Foundation

/// Why only the Battery saver sources run although the preset asks for more.
public enum LocationFallback: String, Codable, Sendable {
    case lowPowerMode
    case thermal
    case lowBattery
    /// The day's minutes are used up; tracking comes back at local midnight.
    case dailyCap
}
