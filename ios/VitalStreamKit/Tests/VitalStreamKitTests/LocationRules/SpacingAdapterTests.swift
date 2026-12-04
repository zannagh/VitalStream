import Foundation
import Testing
@testable import VitalStreamKit

/// Detailed sessions relax while points bunch up and come back when they spread out again.
@Suite struct SpacingAdapterTests {
    private let detailed = SessionPlan(accuracy: .tenMeters, spacing: TrackingSpacing(seconds: 10, meters: 15))
    private let balanced = SessionPlan(accuracy: .hundredMeters, spacing: TrackingSpacing(seconds: 60, meters: 100))

    private func started() -> RulesHarness {
        var harness = RulesHarness(preset: .detailed)
        harness.wake(for: 60)
        return harness
    }

    /// Sends points at 10 s spacing and returns the last decision.
    @discardableResult
    private func feed(_ harness: inout RulesHarness, _ points: [LocationFix]) -> LocationRulesDecision? {
        var last: LocationRulesDecision?
        for point in points {
            harness.advance(10)
            harness.send(.motion(MotionSample(kind: .walking, confidence: .high, start: harness.now)))
            last = harness.send(.fix(point))
        }
        return last
    }

    @Test func standingAtACrossingStepsDownToBalancedThenRests() {
        var harness = started()
        let jitter = [(0.0, 0.0), (2, 1), (-1, 2), (1, -2), (0, 1)]

        #expect(feed(&harness, jitter.dropLast().map { RulesHarness.point($0.0, $0.1, speed: 0) })?.mode == .session(detailed))
        #expect(feed(&harness, [RulesHarness.point(0, 1, speed: 0)])?.mode == .session(balanced))

        let resting = feed(&harness, jitter.map { RulesHarness.point($0.0 * 10, $0.1 * 10, accuracy: 65, speed: 0) })
        #expect(resting?.mode == .resting)
        #expect(resting?.region != nil)
        #expect(resting?.stopAt != nil)
    }

    @Test func aSlowWalkKeepsDetailed() {
        var harness = started()
        let walk = (1...12).map { RulesHarness.point(Double($0) * 8, 0, speed: 0.8) }

        #expect(feed(&harness, walk)?.mode == .session(detailed))
    }

    @Test func joggingKeepsDetailed() {
        var harness = started()
        let jog = (1...12).map { RulesHarness.point(Double($0) * 21, Double($0) * 21, accuracy: 8, speed: 3) }

        #expect(feed(&harness, jog)?.mode == .session(detailed))
    }

    @Test func jitterWithinPoorAccuracyAtAFixedSpotStepsDown() {
        var harness = started()
        let spot = [(0.0, 0.0), (9, 4), (-6, 8), (5, -7), (-8, -3)].map { RulesHarness.point($0.0, $0.1, accuracy: 20) }

        #expect(feed(&harness, spot)?.mode == .session(balanced))
    }

    @Test func movingOnRecoversButOnlyPastTwiceTheSpread() {
        var harness = started()
        feed(&harness, (0..<5).map { RulesHarness.point(Double($0), 0, accuracy: 10) })
        #expect(harness.engine.state.session?.spacing.steps == 1)

        // Threshold 15 m around the centre at 2 m east: 28 m is within twice that, 40 m is past it.
        #expect(feed(&harness, [RulesHarness.point(30, 0, accuracy: 10)])?.mode == .session(balanced))
        #expect(feed(&harness, [RulesHarness.point(42, 0, accuracy: 10)])?.mode == .session(detailed))
    }

    @Test func aRecoveryNeedsFiveFreshPointsBeforeTheNextStepDown() {
        var harness = started()
        feed(&harness, (0..<5).map { _ in RulesHarness.point(0, 0) })
        feed(&harness, [RulesHarness.point(50, 0)])

        #expect(feed(&harness, (0..<3).map { _ in RulesHarness.point(50, 0) })?.mode == .session(detailed))
        #expect(feed(&harness, [RulesHarness.point(50, 0)])?.mode == .session(balanced))
    }

    @Test func aRestingSessionWakesBackUpWhenItLeavesTheSpot() {
        var harness = started()
        feed(&harness, (0..<10).map { RulesHarness.point(0, 0, accuracy: $0 < 5 ? 5 : 65) })
        #expect(harness.engine.state.session?.spacing.steps == 2)

        let woke = harness.send(.wake(.regionExit, fix: RulesHarness.point(200, 0, accuracy: 65), motionHistory: []))
        #expect(woke.mode == .session(balanced))
    }

    @Test func onePoorFixDoesNotRelaxAWalk() {
        var harness = started()
        let walk = (1...5).map { RulesHarness.point(Double($0) * 14, 0, accuracy: $0 == 5 ? 80 : 5, speed: 1.4) }

        #expect(feed(&harness, walk)?.mode == .session(detailed))
        #expect(harness.engine.state.session?.spacing.steps == 0)
    }

    @Test func aBalancedSessionRestsAfterOneStep() {
        var harness = RulesHarness(preset: .balanced)
        harness.wake(for: 60)

        #expect(feed(&harness, (0..<5).map { _ in RulesHarness.point(0, 0, accuracy: 65) })?.mode == .resting)
    }
}
