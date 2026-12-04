import Foundation
import Testing
@testable import VitalStreamKit

/// Starting on wake, the stop rules and the hysteresis between them.
@Suite struct LocationRulesStartStopTests {
    private let balanced = SessionPlan(accuracy: .hundredMeters, spacing: TrackingSpacing(seconds: 60, meters: 100))

    @Test func batterySaverIsTheDefaultAndNeverStarts() {
        var harness = RulesHarness(preset: .batterySaver)
        #expect(LocationRuleSettings.default.preset == .batterySaver)

        let decision = harness.wake(for: 600)

        #expect(decision.mode == .batterySaver)
        #expect(decision.region == nil)
        #expect(decision.fallback == nil)
    }

    @Test func sixtySecondsOfWalkingStartsASession() {
        var harness = RulesHarness()

        #expect(harness.wake(for: 59).mode == .batterySaver)
        #expect(harness.wake(for: 60).mode == .session(balanced))
    }

    @Test func aWakeWithoutActivitySetsTheDepartureRegion() {
        var harness = RulesHarness()

        let decision = harness.wake(for: 10, fix: RulesHarness.point(30, 40))

        #expect(decision.mode == .batterySaver)
        #expect(decision.region == DepartureRegion(around: RulesHarness.point(30, 40)))
        #expect(decision.region?.radius == 150)
    }

    @Test func lowConfidenceDoesNotStart() {
        var harness = RulesHarness()

        #expect(harness.wake(for: 300, confidence: .low).mode == .batterySaver)
        #expect(harness.wake(for: 300, confidence: .medium).mode == .session(balanced))
    }

    @Test func drivingCountsOnlyInACustomRuleThatListsIt() throws {
        var harness = RulesHarness(preset: .detailed)
        #expect(harness.wake(moving: .driving, for: 600).mode == .batterySaver)

        let rule = try ActivityRule(
            kinds: [.driving], accuracy: .kilometer, spacing: TrackingSpacing(seconds: 120, meters: 1000),
            stopAfterMinutes: 10, dailyCapMinutes: 90)
        harness.send(.settings(try LocationRuleSettings(preset: .custom, customRule: rule)))

        let decision = harness.wake(moving: .driving, for: 60)
        #expect(decision.mode == .session(SessionPlan(accuracy: .kilometer, spacing: rule.spacing)))
    }

    @Test func noMotionForTheStopTimeEndsTheSession() {
        var harness = RulesHarness()
        let started = harness.wake(for: 60)
        #expect(started.stopAt == harness.now.addingTimeInterval(5 * 60))

        harness.advance(4 * 60)
        harness.send(.motion(MotionSample(kind: .walking, confidence: .high, start: harness.now)))
        #expect(harness.advance(4 * 60 + 59).mode == .session(balanced))

        let stopped = harness.advance(1)
        #expect(stopped.mode == .batterySaver)
        #expect(stopped.region != nil)
    }

    @Test func stationaryAndSlowSpeedStopAtOnceButUnknownSpeedDoesNot() {
        var harness = RulesHarness()
        harness.wake(for: 60)
        #expect(harness.send(.stationary).mode == .batterySaver)

        harness.advance(600)
        harness.wake(for: 600)
        #expect(harness.send(.fix(RulesHarness.point(5, 0, speed: -1))).mode == .session(balanced))
        #expect(harness.send(.fix(RulesHarness.point(10, 0, speed: 0.6))).mode == .session(balanced))
        #expect(harness.send(.fix(RulesHarness.point(11, 0, speed: 0.4))).mode == .batterySaver)
    }

    @Test func aRestartAfterAStopNeedsThreeMinutesAfterTheStop() {
        var harness = RulesHarness()
        harness.wake(for: 60)
        harness.send(.stationary)

        harness.advance(30)
        // The walk began long before the stop; only the time since the stop counts.
        #expect(harness.wake(for: 3600).mode == .batterySaver)
        harness.advance(149)
        #expect(harness.send(.tick).mode == .batterySaver)
        #expect(harness.advance(1).mode == .session(balanced))
    }

    @Test func aSessionLastsAtMostThreeHours() throws {
        var harness = RulesHarness()
        let rule = try ActivityRule(
            kinds: [.running], accuracy: .tenMeters, spacing: TrackingSpacing(seconds: 10, meters: 15),
            stopAfterMinutes: 5, dailyCapMinutes: 300)
        harness.send(.settings(try LocationRuleSettings(preset: .custom, customRule: rule)))
        harness.wake(moving: .running, for: 60)

        for _ in 0..<44 {
            harness.send(.motion(MotionSample(kind: .running, confidence: .high, start: harness.now)))
            harness.advance(4 * 60)
        }
        harness.send(.motion(MotionSample(kind: .running, confidence: .high, start: harness.now)))
        #expect(harness.advance(4 * 60 - 1).mode != .batterySaver)
        #expect(harness.advance(1).mode == .batterySaver)
        #expect(harness.engine.state.usage.seconds == 3 * 3600)
    }
}
