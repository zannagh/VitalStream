import Foundation
import Testing
@testable import VitalStreamKit

/// A full log drops track points first and visits last.
struct ContextLogPruningTests {
    private func event(_ source: LocationPayload.Source, _ second: Int) -> ContextEvent {
        ContextEvent(
            time: Date(timeIntervalSince1970: 1_780_050_000 + Double(second)), sequence: Int64(second),
            location: LocationPayload(latitude: 0.001, longitude: 0.002, accuracyMeters: 5, source: source))
    }

    private func wifi(_ second: Int) -> ContextEvent {
        ContextEvent(
            time: Date(timeIntervalSince1970: 1_780_050_000 + Double(second)), sequence: Int64(second),
            device: DeviceEventPayload(event: .wifiDisconnected))
    }

    @Test func theCapacityHoldsAboutTwoDaysOfDetailedTracking() {
        #expect(FileContextEventLog.capacity == 20_000)
    }

    @Test func trackPointsGoFirstOldestFirst() {
        let events = [event(.activity, 1), event(.visitArrival, 2), event(.activity, 3), event(.significantChange, 4), event(.activity, 5)]

        let kept = FileContextEventLog.pruned(events, to: 3)

        #expect(kept.map(\.sequence) == [2, 4, 5])
    }

    @Test func otherEventsGoBeforeVisits() {
        let events = [event(.visitArrival, 1), wifi(2), event(.activity, 3), event(.regionExit, 4), event(.visitDeparture, 5)]

        let kept = FileContextEventLog.pruned(events, to: 2)

        #expect(kept.map(\.sequence) == [1, 5])
    }

    @Test func visitsGoOnlyWhenNothingElseIsLeft() {
        let events = [event(.visitArrival, 1), event(.visitDeparture, 2), event(.activity, 3)]

        #expect(FileContextEventLog.pruned(events, to: 1).map(\.sequence) == [2])
        #expect(FileContextEventLog.pruned(events, to: 5).map(\.sequence) == [1, 2, 3])
    }
}
