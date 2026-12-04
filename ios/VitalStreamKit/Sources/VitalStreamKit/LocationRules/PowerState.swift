import Foundation

/// What the phone reports about power. `batteryLevel` is 0...1, or nil when iOS does not know it.
public struct PowerState: Codable, Equatable, Sendable {
    public static let normal = PowerState()

    public let isLowPowerMode: Bool
    public let batteryLevel: Double?
    public let isCharging: Bool
    public let thermal: ThermalLevel

    public init(isLowPowerMode: Bool = false, batteryLevel: Double? = nil, isCharging: Bool = false, thermal: ThermalLevel = .nominal) {
        self.isLowPowerMode = isLowPowerMode
        self.batteryLevel = batteryLevel
        self.isCharging = isCharging
        self.thermal = thermal
    }
}
