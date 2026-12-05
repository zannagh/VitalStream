import Foundation
import Testing
@testable import VitalStreamKit

/// The diagnostics row's numbers: one battery mark per session, and nothing written once recording is off.
@MainActor
@Suite struct LocationDiagnosticsTests {
    @Test func theAskedManagerLivesUntilItAnswers() async {
        let probe = LateAnswerer()
        let asking = Task {
            await HeldUntilAnswered.ask(LateAnswerer()) { manager, done in
                probe.watched = manager
                probe.answer = done
            }
        }
        while probe.answer == nil {
            await Task.yield()
        }
        for _ in 0..<20 {
            await Task.yield()
        }

        #expect(probe.watched != nil)
        probe.answer?()
        await asking.value
    }

    @Test func aSessionIsMarkedOnceAtItsStart_AndAgainWhenItEnds() async {
        let harness = DriverHarness()
        harness.preset = .balanced
        harness.walking(for: 120)
        await harness.driver.power(PowerState(batteryLevel: 0.8))
        await harness.driver.wake(.significantChange, fix: RulesHarness.point(0, 0))
        #expect(harness.diagnostics.batteryAtStart == 0.8 && harness.diagnostics.batteryAtStop == nil)

        await harness.driver.power(PowerState(batteryLevel: 0.7))
        await harness.driver.tick()
        #expect(harness.diagnostics.batteryAtStart == 0.8)

        await harness.driver.power(PowerState(isLowPowerMode: true, batteryLevel: 0.6))
        #expect(harness.diagnostics.batteryAtStop == 0.6)
    }

    @Test func afterTurningOff_NothingIsLeft_AndALateReportWritesNothing() async {
        let harness = DriverHarness()
        harness.preset = .detailed
        harness.walking(for: 120)
        await harness.driver.power(PowerState(batteryLevel: 0.9))
        await harness.driver.wake(.significantChange, fix: RulesHarness.point(0, 0))
        harness.diagnostics.recordMetric(minutes: 12, day: harness.now)

        harness.recording = false
        await harness.driver.turnOff()
        harness.diagnostics.sessionStopped(battery: 0.5)
        harness.diagnostics.recordMetric(minutes: 3, day: harness.now)

        #expect(harness.diagnostics.batteryAtStart == nil && harness.diagnostics.batteryAtStop == nil)
        #expect(harness.diagnostics.metric == nil)
    }
}
