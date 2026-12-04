import Foundation

/// Everything the engine remembers. Codable, so the app can keep it across relaunches.
public struct LocationRulesState: Codable, Equatable, Sendable {
    public static let lowBatteryBelow = 0.2
    public static let lowBatteryEndsAbove = 0.3

    public var settings = LocationRuleSettings.default
    public private(set) var power = PowerState.normal
    /// Set below 20 %; cleared above 30 % or while charging.
    public private(set) var lowBattery = false
    public var session: ActiveSession?
    public var lastStop: Date?
    public var usage = DailyUsage()
    public var motion = MotionHistory()
    public var lastFix: LocationFix?

    public init() {}

    public mutating func update(power: PowerState) {
        self.power = power
        if power.isCharging {
            lowBattery = false
        } else if let level = power.batteryLevel {
            if level < Self.lowBatteryBelow {
                lowBattery = true
            } else if level > Self.lowBatteryEndsAbove {
                lowBattery = false
            }
        }
    }
}
