import Foundation
import Testing
@testable import VitalStreamKit

/// Presets, custom rules and their validation, also when decoding.
@Suite struct LocationRuleSettingsTests {
    private let spacing = TrackingSpacing(seconds: 30, meters: 50)

    @Test func presetsHaveTheDecidedCapsAndLeaveDrivingOut() throws {
        let balanced = try #require(LocationPreset.balanced.rule)
        let detailed = try #require(LocationPreset.detailed.rule)

        #expect(balanced.dailyCapMinutes == 60)
        #expect(detailed.dailyCapMinutes == 180)
        #expect(balanced.accuracy == .hundredMeters)
        #expect(detailed.spacing == TrackingSpacing(seconds: 10, meters: 15))
        #expect(!balanced.kinds.contains(.driving))
        #expect(!detailed.kinds.contains(.driving))
        #expect(LocationPreset.batterySaver.rule == nil)
    }

    @Test func aCustomRuleRoundTrips() throws {
        let rule = try ActivityRule(
            kinds: [.cycling, .driving], accuracy: .hundredMeters, spacing: spacing, stopAfterMinutes: 30,
            dailyCapMinutes: 180)
        let settings = try LocationRuleSettings(preset: .custom, customRule: rule)

        let decoded = try JSONDecoder().decode(LocationRuleSettings.self, from: JSONEncoder().encode(settings))

        #expect(decoded == settings)
        #expect(decoded.activeRule == rule)
    }

    @Test func aKeptCustomRuleDoesNotRunUnderAnotherPreset() throws {
        let rule = try ActivityRule(kinds: [.walking], accuracy: .kilometer, spacing: spacing, stopAfterMinutes: 1, dailyCapMinutes: 1)
        let settings = try LocationRuleSettings(preset: .balanced, customRule: rule)

        #expect(settings.activeRule == LocationPreset.balanced.rule)
    }

    @Test(arguments: [
        (0, 60, LocationRuleSettingsError.stopAfterOutOfRange(0)),
        (31, 60, .stopAfterOutOfRange(31)),
        (5, 0, .dailyCapOutOfRange(0)),
        (5, 181, .dailyCapOutOfRange(181)),
    ])
    func outOfRangeMinutesAreRefused(stopAfter: Int, cap: Int, error: LocationRuleSettingsError) {
        #expect(throws: error) {
            try ActivityRule(kinds: [.walking], accuracy: .tenMeters, spacing: spacing, stopAfterMinutes: stopAfter, dailyCapMinutes: cap)
        }
    }

    @Test func emptyKindsBadSpacingAndAMissingCustomRuleAreRefused() {
        #expect(throws: LocationRuleSettingsError.noActivity) {
            try ActivityRule(kinds: [], accuracy: .tenMeters, spacing: spacing, stopAfterMinutes: 5, dailyCapMinutes: 60)
        }
        let bad = TrackingSpacing(seconds: 1, meters: 1)
        #expect(throws: LocationRuleSettingsError.spacingOutOfRange(bad)) {
            try ActivityRule(kinds: [.walking], accuracy: .tenMeters, spacing: bad, stopAfterMinutes: 5, dailyCapMinutes: 60)
        }
        #expect(throws: LocationRuleSettingsError.customRuleMissing) {
            try LocationRuleSettings(preset: .custom)
        }
    }

    /// Values the enums accept but the rules do not: these must fail in validation, not in decoding the enums.
    @Test(arguments: [
        #"{"preset":"custom"}"#,
        #"{"preset":"custom","customRule":{"kinds":["walking"],"accuracy":10,"spacing":{"seconds":10,"meters":15},"stopAfterMinutes":45,"dailyCapMinutes":60}}"#,
        #"{"preset":"custom","customRule":{"kinds":["walking"],"accuracy":10,"spacing":{"seconds":5,"meters":15},"stopAfterMinutes":5,"dailyCapMinutes":60}}"#,
        #"{"preset":"custom","customRule":{"kinds":["walking"],"accuracy":10,"spacing":{"seconds":10,"meters":10},"stopAfterMinutes":5,"dailyCapMinutes":60}}"#,
        #"{"preset":"custom","customRule":{"kinds":["walking"],"accuracy":10,"spacing":{"seconds":10,"meters":15},"stopAfterMinutes":5,"dailyCapMinutes":1440}}"#,
    ])
    func invalidStoredSettingsDoNotDecode(json: String) {
        #expect(throws: LocationRuleSettingsError.self) {
            try JSONDecoder().decode(LocationRuleSettings.self, from: Data(json.utf8))
        }
    }

    @Test func aCustomRuleCannotAskForMoreThanDetailed() {
        #expect(throws: LocationRuleSettingsError.self) {
            try ActivityRule(
                kinds: [.walking], accuracy: .tenMeters, spacing: TrackingSpacing(seconds: 1, meters: 1),
                stopAfterMinutes: 5, dailyCapMinutes: 180)
        }
        #expect(throws: LocationRuleSettingsError.dailyCapOutOfRange(1440)) {
            try ActivityRule(
                kinds: [.walking], accuracy: .tenMeters, spacing: TrackingSpacing(seconds: 10, meters: 15),
                stopAfterMinutes: 5, dailyCapMinutes: 1440)
        }
    }

    @Test func theEngineStateRoundTrips() throws {
        var harness = RulesHarness(preset: .detailed)
        harness.wake(for: 60)
        harness.send(.fix(RulesHarness.point(3, 4)))

        let data = try JSONEncoder().encode(harness.engine.state)

        #expect(try JSONDecoder().decode(LocationRulesState.self, from: data) == harness.engine.state)
    }
}
