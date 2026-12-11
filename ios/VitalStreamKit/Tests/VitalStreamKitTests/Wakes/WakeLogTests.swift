import Foundation
import Testing
@testable import VitalStreamKit

@MainActor
struct WakeLogTests {
    @Test func keepsTheNewestWakesOverAppStarts() throws {
        let defaults = try #require(UserDefaults(suiteName: "wake-log-\(UUID())"))
        let log = WakeLog(defaults: defaults)
        var last = UUID()
        for _ in 0..<(WakeLog.capacity + 5) {
            last = log.begin(.observer)
        }
        log.finish(last, .uploaded(7))
        log.noteDelivery(refused: ["b", "a"])
        let reloaded = WakeLog(defaults: defaults)
        #expect(reloaded.entries.count == WakeLog.capacity)
        #expect(reloaded.entries.first?.id == last && reloaded.entries.first?.outcome == .uploaded(7))
        #expect(reloaded.refusedDelivery == ["a", "b"])
    }

    @Test func theFirstOutcomeStays() {
        let log = WakeLog(defaults: nil)
        let id = log.begin(.unlock)
        log.finish(id, .cutShort)
        log.finish(id, .uploaded(3))
        #expect(log.entries.first?.outcome == .cutShort)
    }

    @Test func joinedWakesReadAsWakesNotUploads() {
        let log = WakeLog(defaults: nil)
        let id = log.begin(.observer)
        #expect(log.entries.first?.title == "Health update")
        #expect(log.entries.first?.status == "Not finished")
        for _ in 0..<195 {
            log.joined(id)
        }
        log.finish(id, .locked)
        #expect(log.entries.first?.title == "Health updates ×196")
        let refresh = log.begin(.refresh)
        log.joined(refresh)
        #expect(log.entries.first?.title == "Background refresh, 2 wakes")
    }

    @Test func outcomesNameTheStopWithoutHealthValues() {
        #expect(WakeOutcome.of(completed: false, report: SyncReport(), stop: .offline) == .noNetwork)
        #expect(WakeOutcome.of(completed: false, report: SyncReport(), stop: .interrupted) == .cutShort)
        #expect(WakeOutcome.of(completed: false, report: SyncReport(), stop: .mobileDataOff) == .waitingForWiFi)
        #expect(WakeOutcome.of(completed: false, report: SyncReport(), stop: .serverBusy) == .stopped("Server busy"))
        #expect(WakeOutcome.of(completed: true, report: SyncReport(uploaded: 5), stop: nil).text == "Uploaded 5")
    }
}
