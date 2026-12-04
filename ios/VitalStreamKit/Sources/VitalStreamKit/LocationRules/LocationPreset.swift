import Foundation

/// How much the phone records. Battery saver is the default: significant change, visits and the Wi-Fi fix only.
public enum LocationPreset: String, Codable, Sendable, CaseIterable {
    case batterySaver
    case balanced
    case detailed
    case custom

    /// The rule a fixed preset runs; nil for Battery saver and for custom, whose rule is in the settings.
    public var rule: ActivityRule? {
        switch self {
        case .batterySaver, .custom:
            nil
        case .balanced:
            ActivityRule(
                presetKinds: ActivityRule.footAndBike,
                accuracy: .hundredMeters,
                spacing: TrackingSpacing(seconds: 60, meters: 100),
                stopAfterMinutes: ActivityRule.presetStopAfterMinutes,
                dailyCapMinutes: 60)
        case .detailed:
            ActivityRule(
                presetKinds: ActivityRule.footAndBike,
                accuracy: .tenMeters,
                spacing: TrackingSpacing(seconds: 10, meters: 15),
                stopAfterMinutes: ActivityRule.presetStopAfterMinutes,
                dailyCapMinutes: 180)
        }
    }
}
