import Foundation

/// Why settings were refused.
public enum LocationRuleSettingsError: Error, Equatable, Sendable {
    case noActivity
    case stopAfterOutOfRange(Int)
    case dailyCapOutOfRange(Int)
    case spacingOutOfRange(TrackingSpacing)
    case customRuleMissing
}
