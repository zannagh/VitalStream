import Foundation
import Testing
@testable import VitalStreamKit

/// Daily caps per local day, including days with a DST change.
@Suite struct LocationRulesCapTests {
    private func walk(_ harness: inout RulesHarness, minutes: Int) {
        for _ in 0..<minutes {
            harness.send(.motion(MotionSample(kind: .walking, confidence: .high, start: harness.now)))
            harness.advance(60)
        }
    }

    @Test(arguments: [(LocationPreset.balanced, 60), (.detailed, 180)])
    func theCapEndsTrackingUntilLocalMidnight(preset: LocationPreset, cap: Int) {
        var harness = RulesHarness(preset: preset)
        harness.now = harness.date(2026, 6, 10, 9)
        harness.wake(for: 60)
        walk(&harness, minutes: cap)

        let capped = harness.send(.tick)
        #expect(capped.mode == .batterySaver)
        #expect(capped.fallback == .dailyCap)
        #expect(capped.nextCheck == harness.date(2026, 6, 11, 0))
        #expect(harness.wake(for: 600).fallback == .dailyCap)

        harness.now = harness.date(2026, 6, 11, 0)
        #expect(harness.wake(for: 600).mode != .batterySaver)
    }

    @Test func theCapStopsASessionAtTheMinute() {
        var harness = RulesHarness()
        harness.now = harness.date(2026, 6, 10, 9)
        let started = harness.wake(for: 60)
        #expect(started.stopAt == harness.now.addingTimeInterval(300))

        walk(&harness, minutes: 58)
        harness.send(.motion(MotionSample(kind: .walking, confidence: .high, start: harness.now)))
        #expect(harness.send(.tick).stopAt == harness.now.addingTimeInterval(120))
    }

    @Test func aSessionOverMidnightCountsOnlyTheNewDay() {
        var harness = RulesHarness()
        harness.now = harness.date(2026, 6, 10, 23, 40)
        harness.wake(for: 60)
        walk(&harness, minutes: 30)

        let today = LocalDay(harness.now, calendar: harness.calendar)
        #expect(harness.engine.state.usage.seconds(on: today) == 10 * 60)
    }

    @Test func midnightOnTheShortSpringDayIs23HoursAway() {
        let harness = RulesHarness()
        let morning = harness.date(2026, 3, 29, 0, 30)
        let next = LocalDay.nextStart(after: morning, calendar: harness.calendar)

        #expect(next == harness.date(2026, 3, 30, 0))
        #expect(next.timeIntervalSince(harness.calendar.startOfDay(for: morning)) == 23 * 3600)
    }

    @Test func midnightOnTheLongAutumnDayIs25HoursAway() {
        let harness = RulesHarness()
        let lateEvening = harness.date(2026, 10, 25, 23, 59)
        let next = LocalDay.nextStart(after: lateEvening, calendar: harness.calendar)

        #expect(next == harness.date(2026, 10, 26, 0))
        #expect(next.timeIntervalSince(harness.calendar.startOfDay(for: lateEvening)) == 25 * 3600)
    }

    @Test func aDayWithoutMidnightStartsAtOneOClock() {
        // São Paulo skipped 00:00–01:00 on 4 November 2018.
        let harness = RulesHarness(timeZone: "America/Sao_Paulo")
        let next = LocalDay.nextStart(after: harness.date(2018, 11, 3, 22), calendar: harness.calendar)

        #expect(harness.calendar.component(.hour, from: next) == 1)
        #expect(LocalDay(next, calendar: harness.calendar) == LocalDay(harness.date(2018, 11, 4, 12), calendar: harness.calendar))
    }

    @Test func theCapHoldsThroughTheLongAutumnDayUntilItsMidnight() {
        var harness = RulesHarness()
        harness.now = harness.date(2026, 10, 25, 8)
        harness.wake(for: 60)
        walk(&harness, minutes: 60)

        harness.now = harness.date(2026, 10, 25, 23, 59)
        let capped = harness.wake(for: 600)
        #expect(capped.fallback == .dailyCap)
        #expect(capped.nextCheck == harness.date(2026, 10, 26, 0))

        harness.now = harness.date(2026, 10, 26, 0)
        #expect(harness.wake(for: 600).mode != .batterySaver)
    }

    @Test func allPresetsShareOneDailyBudget() {
        var harness = RulesHarness()
        harness.now = harness.date(2026, 6, 10, 9)
        harness.wake(for: 60)
        walk(&harness, minutes: 60)
        #expect(harness.send(.tick).fallback == .dailyCap)

        harness.send(.settings(try! LocationRuleSettings(preset: .detailed)))
        harness.advance(LocationRulesEngine.restartActivity)
        let started = harness.wake(for: 600)
        #expect(started.mode != .batterySaver)
        #expect(started.stopAt == harness.now.addingTimeInterval(5 * 60))
        walk(&harness, minutes: 120)
        #expect(harness.send(.tick).fallback == .dailyCap)
    }
}
