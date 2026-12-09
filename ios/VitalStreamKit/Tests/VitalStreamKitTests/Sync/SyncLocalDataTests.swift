import Foundation
import Testing
@testable import VitalStreamKit

/// What stays on the phone: nothing about types in the state, and nothing at all after unpairing.
struct SyncLocalDataTests {
    private static let heart = "HKQuantityTypeIdentifierHeartRate"
    let fixture: SyncFixture

    init() throws {
        fixture = try SyncFixture()
        let states = fixture.states
        fixture.store.onWipe.withLock { $0 = { try? states.delete() } }
    }

    private func source() -> FakeHealthSource {
        FakeHealthSource([Self.heart: [([FakeHealthSource.sample()], [])]])
    }

    @Test func whenATypeLastArrivedIsNotSaved() async throws {
        let engine = fixture.engine(source())
        _ = try await engine.run()
        #expect(engine.lastSeen() == [Self.heart: FakeSyncServer.now])
        let saved = try #require(try fixture.states.load())
        let json = try #require(try JSONSerialization.jsonObject(with: JSONEncoder().encode(saved)) as? [String: Any])
        #expect(Set(json.keys) == [
            "deviceId", "sourceSalt", "lastCompleted", "scan", "windowStart", "recentAnchors", "historyAnchors",
            "nextGroup", "rescanPending", "knownTypes", "newTypes", "deferredSeries", "summaryNext", "resync",
        ])
        #expect(fixture.engine(source()).lastSeen().isEmpty)
    }

    @Test func wipingThePairingRemovesTheState() async throws {
        let engine = fixture.engine(source())
        _ = try await engine.run()
        try fixture.store.wipe()
        #expect(try fixture.states.load() == nil)
        #expect(engine.lastSeen().isEmpty)
    }

    @Test func aSyncRunningDuringTheWipeDoesNotBringTheStateBack() async throws {
        let engine = fixture.engine(source(), device: WipingDevice(fixture: fixture))
        let stop = await fixture.stop { _ = try await engine.run() }
        #expect(stop == .notPaired)
        #expect(try fixture.states.load() == nil)
    }
}
