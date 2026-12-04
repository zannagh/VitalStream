import Foundation
import Testing
@testable import VitalStreamKit

/// Late inputs, a clock that goes back, a time zone change and stored state that cannot be right.
@Suite struct LocationRulesClockTests {
    private func walk(_ harness: inout RulesHarness, minutes: Int) {
        for _ in 0..<minutes {
            harness.send(.motion(MotionSample(kind: .walking, confidence: .high, start: harness.now)))
            harness.advance(60)
        }
    }

    @Test func aLateTickCountsOnlyUpToTheStop() {
        var harness = RulesHarness()
        let start = harness.now
        harness.wake(for: 60)
        harness.advance(60)
        harness.send(.motion(MotionSample(kind: .stationary, confidence: .high, start: harness.now)))

        let late = harness.advance(3600)

        #expect(late.mode == .batterySaver)
        #expect(late.fallback == nil)
        #expect(harness.engine.state.usage.seconds == 360)
        #expect(harness.engine.state.lastStop == start.addingTimeInterval(360))
    }

    @Test func aLateTickDuringAWalkCountsOnlyUpToTheLastReport() {
        var harness = RulesHarness()
        let start = harness.now
        harness.wake(for: 60)

        let late = harness.advance(2 * 3600)

        #expect(late.mode == .batterySaver)
        #expect(late.fallback == nil)
        #expect(harness.engine.state.usage.seconds == 300)
        #expect(harness.engine.state.lastStop == start.addingTimeInterval(300))
    }

    @Test func aClockGoingBackStillCountsAndStops() {
        var harness = RulesHarness()
        harness.wake(for: 60)
        harness.now = harness.now.addingTimeInterval(-2 * 3600)

        walk(&harness, minutes: 90)

        #expect(harness.send(.tick).fallback == .dailyCap)
        #expect(harness.engine.state.usage.seconds == 3600)
    }

    @Test func flyingWestAfterMidnightKeepsTheCap() {
        var harness = RulesHarness()
        harness.now = harness.date(2026, 6, 11, 0, 30)
        harness.wake(for: 60)
        walk(&harness, minutes: 60)
        #expect(harness.send(.tick).fallback == .dailyCap)

        var newYork = Calendar(identifier: .gregorian)
        newYork.timeZone = TimeZone(identifier: "America/New_York")!
        harness.engine.calendar = newYork

        // 19:30 on 10 June in New York: an earlier local day must not bring a fresh cap.
        #expect(harness.wake(for: 600).fallback == .dailyCap)
    }

    @Test(arguments: [
        #"{"seconds":-100000}"#,
        #"{"seconds":1000000}"#,
    ])
    func impossibleUsageDoesNotDecode(json: String) {
        #expect(throws: DecodingError.self) {
            try JSONDecoder().decode(DailyUsage.self, from: Data(json.utf8))
        }
    }

    @Test func aSessionCountedBeforeItsStartDoesNotDecode() {
        let json = #"{"start":1000,"lastMotion":1000,"countedUntil":500,"spacing":{"steps":0,"points":[],"threshold":0}}"#

        #expect(throws: DecodingError.self) {
            try JSONDecoder().decode(ActiveSession.self, from: Data(json.utf8))
        }
    }
}
