import Foundation

/// The phone's thermal state. From `.serious` on, no session runs.
public enum ThermalLevel: Int, Codable, Sendable, Comparable {
    case nominal
    case fair
    case serious
    case critical

    public static func < (lhs: ThermalLevel, rhs: ThermalLevel) -> Bool {
        lhs.rawValue < rhs.rawValue
    }
}
