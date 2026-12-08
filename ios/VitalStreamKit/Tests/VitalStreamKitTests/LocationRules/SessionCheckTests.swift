import Foundation
import Testing
@testable import VitalStreamKit

/// Why a wake started a session or did not, as the diagnostics row shows it; and that a walk under way for longer than
/// the engine's own window still starts one.
@MainActor
@Suite struct SessionCheckTests {
    @Test func aWalkThatBeganLongBeforeTheWake_StartsASession() async {
        let harness = DriverHarness()
        harness.preset = .detailed
        // One sample: Core Motion reports a steady walk once, when it begins, twelve minutes before the wake.
        harness.walking(for: 12 * 60)

        await harness.driver.wake(.visitDeparture, fix: RulesHarness.point(0, 0))

        #expect(harness.fakes.started == [.tenMeters])
        #expect(harness.diagnostics.lastCheck?.outcome == .started)
        #expect(harness.diagnostics.lastCheck?.wake == .visitDeparture)
        #expect(harness.diagnostics.sessionStart == harness.now)
    }

    @Test func anEmptyMotionRead_IsToldApart() async {
        let harness = DriverHarness()
        harness.preset = .detailed

        await harness.driver.wake(.significantChange, fix: RulesHarness.point(0, 0))

        #expect(harness.fakes.started.isEmpty)
        #expect(harness.diagnostics.lastCheck == LastSessionCheck(
            time: harness.now, wake: .significantChange, outcome: .noMotionData, motionSamples: 0))
    }

    @Test func standingStill_IsNotMoving() async {
        let harness = DriverHarness()
        harness.preset = .detailed
        harness.fakes.history = [MotionSample(kind: .stationary, confidence: .high, start: harness.now.addingTimeInterval(-60))]

        await harness.driver.wake(.significantChange, fix: RulesHarness.point(0, 0))

        #expect(harness.diagnostics.lastCheck?.outcome == .notMoving)
        #expect(harness.diagnostics.lastCheck?.motionSamples == 1)
    }

    @Test func aWalkTooShort_SaysHowLong() async {
        let harness = DriverHarness()
        harness.preset = .detailed
        harness.walking(for: 40)

        await harness.driver.wake(.regionExit, fix: nil)

        #expect(harness.diagnostics.lastCheck?.outcome == .tooShort)
        #expect(harness.diagnostics.lastCheck?.activeSeconds == 40)
    }

    @Test func lowPowerMode_IsTheReason() async {
        let harness = DriverHarness()
        harness.preset = .detailed
        harness.walking(for: 600)
        await harness.driver.power(PowerState(isLowPowerMode: true, batteryLevel: 0.9))

        await harness.driver.wake(.significantChange, fix: RulesHarness.point(0, 0))

        #expect(harness.diagnostics.lastCheck?.outcome == .lowPowerMode)
    }

    @Test func refusedLiveUpdates_AreReported_AndAskedForAgain() async {
        let harness = DriverHarness()
        harness.preset = .detailed
        harness.walking(for: 600)
        harness.fakes.refusesLive = true

        await harness.driver.wake(.significantChange, fix: RulesHarness.point(0, 0))
        #expect(harness.diagnostics.lastCheck?.outcome == .liveUpdatesRefused)

        harness.fakes.refusesLive = false
        harness.now = harness.now.addingTimeInterval(30)
        await harness.driver.tick()
        #expect(harness.fakes.started == [.tenMeters, .tenMeters])
        await harness.driver.liveFix(RulesHarness.point(10, 0, accuracy: 5, speed: 1.4))
        #expect(harness.tracks.count == 1)
    }

    @Test func aSecondWakeDuringASession_SaysRunning() async {
        let harness = DriverHarness()
        harness.preset = .detailed
        harness.walking(for: 600)
        await harness.driver.wake(.significantChange, fix: RulesHarness.point(0, 0))

        harness.now = harness.now.addingTimeInterval(60)
        await harness.driver.wake(.visitDeparture, fix: RulesHarness.point(50, 0))

        #expect(harness.diagnostics.lastCheck?.outcome == .running)
        #expect(harness.fakes.started == [.tenMeters])
    }

    @Test func turningOff_ErasesTheCheckAndTheTimes() async {
        let harness = DriverHarness()
        harness.preset = .detailed
        harness.walking(for: 600)
        await harness.driver.wake(.significantChange, fix: RulesHarness.point(0, 0))

        harness.recording = false
        await harness.driver.turnOff()

        #expect(harness.diagnostics.lastCheck == nil && harness.diagnostics.sessionStart == nil)
    }
}
