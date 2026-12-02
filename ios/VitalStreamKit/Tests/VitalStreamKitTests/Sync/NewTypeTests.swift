import Foundation
import Testing
@testable import VitalStreamKit

/// A type that appears after the first sync reads its recent window at once and its history on Wi-Fi or power.
struct NewTypeTests {
    private static let heart = "HKQuantityTypeIdentifierHeartRate"
    private static let rowing = "HKQuantityTypeIdentifierRowingSpeed"
    let fixture: SyncFixture

    init() throws {
        fixture = try SyncFixture()
    }

    private func saveState(knowing known: [String]?) throws {
        var state = SyncState(deviceId: fixture.record.deviceId, now: FakeSyncServer.now)
        state.knownTypes = known
        try fixture.states.save(state)
    }

    private func source() -> (FakeHealthSource, recent: HealthSample, history: HealthSample) {
        let recent = FakeHealthSource.sample(Self.rowing)
        let history = FakeHealthSource.sample(Self.rowing)
        let other = FakeHealthSource.sample(Self.heart)
        let source = FakeHealthSource(
            [Self.rowing: [([history], [])], Self.heart: [([other], [])]], recent: [Self.rowing: [([recent], [])]])
        return (source, recent, history)
    }

    @Test func aNewTypesHistoryWaitsForWiFiOrPowerButItsRecentWindowDoesNot() async throws {
        try saveState(knowing: [Self.heart])
        let (source, recent, history) = source()

        // The known type's own history is held too: it is not the recent window.
        let stop = await fixture.stop { _ = try await fixture.engine(source, bulkAllowed: false).run() }

        #expect(stop == .waitingForWiFiOrPower)
        let sent = fixture.server.batches.flatMap { $0.samples.map(\.uuid) }
        #expect(sent.contains(recent.uuid) && !sent.contains(history.uuid))
        #expect(!source.historyQueries.contains(Self.rowing))
        #expect(source.historyQueries.contains(Self.heart))
        #expect(try fixture.states.load()?.newTypes == [Self.rowing])

        _ = try await fixture.engine(source, bulkAllowed: true).run()

        #expect(fixture.server.batches.flatMap { $0.samples.map(\.uuid) }.contains(history.uuid))
        #expect(try fixture.states.load()?.newTypes == [])
    }

    @Test func aFirstSyncMarksNothingNew() async throws {
        let (source, _, history) = source()
        // With history allowed (Wi-Fi, charging or Everything) a first sync sends it all.
        _ = try await fixture.engine(source, bulkAllowed: true).run()
        #expect(fixture.server.batches.flatMap { $0.samples.map(\.uuid) }.contains(history.uuid))
        let state = try #require(try fixture.states.load())
        #expect(state.newTypes.isEmpty && state.knownTypes?.contains(Self.rowing) == true)

    }

    @Test func aStateFromBeforeKnownTypesTreatsTypesWithoutAnAnchorAsNew() async throws {
        var state = SyncState(deviceId: fixture.record.deviceId, now: FakeSyncServer.now)
        state.lastCompleted = FakeSyncServer.now
        state.historyAnchors[Self.heart] = Data([1])
        try fixture.states.save(state)
        let (source, recent, history) = source()

        _ = try await fixture.engine(source, bulkAllowed: false).run()

        let sent = fixture.server.batches.flatMap { $0.samples.map(\.uuid) }
        #expect(sent.contains(recent.uuid) && !sent.contains(history.uuid))
        #expect(!source.historyQueries.contains(Self.rowing))
        #expect(try fixture.states.load()?.newTypes == [Self.rowing])
    }

    @Test func aStateThatNeverSyncedMarksNothingNewEvenWithoutKnownTypes() {
        var state = SyncState(deviceId: UUID(), now: Date())
        state.noteTypes(["a", "b"])
        #expect(state.newTypes.isEmpty && state.knownTypes == ["a", "b"])
    }

    @Test func aTypeThatArrivesLaterIsNewOnlyOnce() {
        var state = SyncState(deviceId: UUID(), now: Date())
        state.noteTypes(["a"])
        state.noteTypes(["a", "b"])
        #expect(state.newTypes == ["b"])
        state.noteTypes(["a", "b"])
        #expect(state.newTypes == ["b"])
        state.historyRead(of: "b")
        state.noteTypes(["a", "b"])
        #expect(state.newTypes.isEmpty)
    }
}
