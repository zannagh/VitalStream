import Foundation
import Testing
@testable import VitalStreamKit

/// A fix or visit iOS hands over again is recorded once: in the same run, after a relaunch, and after the first was
/// sent and dropped.
struct ContextLogDuplicateTests {
    private static let time = Date(timeIntervalSince1970: 1_780_050_000.25)

    private func url() -> URL {
        FileManager.default.temporaryDirectory.appendingPathComponent("dup-\(UUID().uuidString).json")
    }

    private func location(_ source: LocationPayload.Source, at time: Date = Self.time, latitude: Double = 52.5) -> ContextEvent {
        ContextEvent(time: time, location: LocationPayload(latitude: latitude, longitude: 13.4, accuracyMeters: 30, source: source))
    }

    @Test func theSameVisitTwice_IsRecordedOnce() {
        let log = FileContextEventLog(url: url(), now: { Self.time })

        log.record(location(.visitDeparture))
        log.record(location(.visitDeparture))

        #expect(log.events(of: ContextEvent.visitType, after: 0, limit: 10).count == 1)
    }

    @Test func aWifiFixReportedAgainAsAMove_StaysTheWifiFix() {
        let log = FileContextEventLog(url: url(), now: { Self.time })

        log.record(location(.wifiChange))
        log.record(location(.significantChange))
        log.record(location(.significantChange))

        let kept = log.events(of: ContextEvent.locationType, after: 0, limit: 10)
        #expect(kept.map { $0.location?.source } == [.wifiChange])
    }

    @Test func anotherTimeOrPlace_IsAnotherEvent() {
        let log = FileContextEventLog(url: url(), now: { Self.time })

        log.record(location(.significantChange))
        log.record(location(.significantChange, at: Self.time.addingTimeInterval(1)))
        log.record(location(.significantChange, latitude: 52.6))
        log.record(location(.visitArrival))

        #expect(log.events(of: ContextEvent.locationType, after: 0, limit: 10).count == 3)
        #expect(log.events(of: ContextEvent.visitType, after: 0, limit: 10).count == 1)
    }

    @Test func aRepeatAfterARelaunch_IsCaughtFromTheJournal() {
        let file = url()
        FileContextEventLog(url: file, now: { Self.time }).record(location(.visitDeparture))

        let relaunched = FileContextEventLog(url: file, now: { Self.time })
        relaunched.record(location(.visitDeparture))

        #expect(relaunched.events(of: ContextEvent.visitType, after: 0, limit: 10).count == 1)
    }

    @Test func aRepeatAfterTheFirstWasSentAndDropped_IsCaught() {
        let file = url()
        let log = FileContextEventLog(url: file, now: { Self.time })
        log.record(location(.visitDeparture))
        log.drop(type: ContextEvent.visitType, upTo: 1)

        let relaunched = FileContextEventLog(url: file, now: { Self.time })
        relaunched.record(location(.visitDeparture))

        #expect(relaunched.events(of: ContextEvent.visitType, after: 0, limit: 10).isEmpty)
    }

    @Test func deviceEventsAndDeletionsAreKeyedAsTheyShouldBe() {
        let deletion = ContextEvent(deleting: UUID(), of: ContextEvent.workoutType, time: Self.time)
        let wifi = ContextEvent(time: Self.time, device: DeviceEventPayload(event: .wifiConnected))
        var keys = RecentEventKeys()

        #expect(RecentEventKeys.key(of: deletion) == nil)
        let deletions = (keys.admit(deletion), keys.admit(deletion))
        let wifis = (keys.admit(wifi), keys.admit(wifi))
        #expect(deletions == (true, true))
        #expect(wifis == (true, false))
    }

    @Test func onlyTheLatestKeysAreKept() {
        var keys = RecentEventKeys()
        for second in 0...RecentEventKeys.keep {
            _ = keys.admit(location(.significantChange, at: Self.time.addingTimeInterval(Double(second))))
        }

        let oldestAgain = keys.admit(location(.significantChange))
        #expect(keys.keys.count == RecentEventKeys.keep)
        #expect(oldestAgain)
    }

    @Test func trackPointsTakeNoKey_SoTheyNeverPushOutAVisit() {
        var keys = RecentEventKeys()
        let first = keys.admit(location(.visitDeparture))
        var tracks: [Bool] = []
        for second in 1...(2 * RecentEventKeys.keep) {
            tracks.append(keys.admit(location(.activity, at: Self.time.addingTimeInterval(Double(second)))))
        }
        let again = keys.admit(location(.visitDeparture))

        #expect(first && tracks.allSatisfy { $0 })
        #expect(!again)
    }
}
