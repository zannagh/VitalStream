import Foundation
import Testing
@testable import VitalStreamKit

/// Context data while things change under a running sync: "Sync now", retries and the account switch going off.
@Suite struct ContextRaceTests {
    private static let heartRate = "HKQuantityTypeIdentifierHeartRate"
    private let fixture = try! SyncFixture()

    private func withContextKeys() {
        fixture.change { $0.keys.groups["location"] = .init(); $0.keys.groups["device"] = .init() }
    }

    private func contextSource(allowed: @escaping @Sendable () -> Bool = { true }) -> ContextChangeSource {
        let log = MemoryContextLog()
        log.record(ContextTests.place())
        log.record(ContextTests.wifi())
        let base = FakeHealthSource([Self.heartRate: [([FakeHealthSource.sample()], [])]])
        return ContextChangeSource(base: base, log: log, isEnabled: allowed)
    }

    private var pausedUntil: Date? {
        fixture.states.state.withLock { $0?.contextPausedUntil }
    }

    @Test func syncNowDuringARunningSyncEndsTheContextPause() async throws {
        withContextKeys()
        let held = Locked<SyncEngine?>(nil)
        let paused = Locked(false)
        // The pause is saved; "Sync now" arrives while the same run is still uploading the next group.
        let device = ScriptedDevice(server: fixture.server) { batch in
            if batch.group == "location" {
                paused.withLock { $0 = true }
                throw APIError.status(423)
            }
            if paused.withLock({ $0 }) {
                held.withLock { $0 }?.clearPause()
            }
        }
        let engine = fixture.engine(contextSource(), device: device)
        held.withLock { $0 = engine }
        fixture.states.state.withLock { $0 = SyncState(deviceId: fixture.record.deviceId, now: FakeSyncServer.now) }
        fixture.states.state.withLock { $0?.nextGroup = "location" }

        _ = try await engine.run()

        #expect(paused.withLock { $0 })
        #expect(pausedUntil == nil)
    }

    @Test func aRefusalOfARequestSentBeforeSyncNowLeavesNoPause() async throws {
        withContextKeys()
        let held = Locked<SyncEngine?>(nil)
        let device = ScriptedDevice(server: fixture.server) { batch in
            if batch.group == "location" {
                held.withLock { $0 }?.clearPause()
                throw APIError.status(423)
            }
        }
        let engine = fixture.engine(contextSource(), device: device)
        held.withLock { $0 = engine }

        _ = try await engine.run()

        #expect(pausedUntil == nil)
    }

    @Test func aRefusalAfterSyncNowStillPauses() async throws {
        withContextKeys()
        let engine = fixture.engine(contextSource(), device: ScriptedDevice(server: fixture.server) { batch in
            if batch.group == "location" {
                throw APIError.status(423)
            }
        })
        engine.clearPause()

        _ = try await engine.run()

        #expect(pausedUntil != nil)
    }

    @Test func aLaterRunKeepsAPauseSetAfterAnEarlierSyncNow() async throws {
        withContextKeys()
        let source = contextSource()
        let engine = fixture.engine(source, device: ScriptedDevice(server: fixture.server) { batch in
            if batch.group == "location" {
                throw APIError.status(423)
            }
        })
        engine.clearPause()
        _ = try await engine.run()
        #expect(pausedUntil != nil)

        _ = try await engine.run()

        #expect(pausedUntil != nil)
    }

    @Test(arguments: [409, 423]) func theAppIsToldAtOnceWhenARefusalShowsContextOff(status: Int) async throws {
        withContextKeys()
        let server = fixture.server
        let reports = Locked<[Bool]>([])
        let device = ScriptedDevice(server: server) { batch in
            if batch.group == "device" {
                server.state.withLock {
                    $0.keys.groups["location"] = nil
                    $0.keys.groups["device"] = nil
                    $0.counter = 2
                }
                throw APIError.status(status)
            }
        }
        let engine = SyncEngine(
            store: fixture.store, device: device, source: contextSource(), states: fixture.states,
            now: { FakeSyncServer.now },
            onContextAllowed: { report in report.apply { reports.withLock { $0.append(report.allowed) } } },
            phoneKeys: fixture.phoneKeys, wait: { _ in })

        _ = try await engine.run()

        #expect(reports.withLock { Array($0.prefix(2)) } == [true, false])
    }

    @Test func aHistoryRetryAsksTheNetworkRuleAgain() async throws {
        let history = Locked(true)
        let attempts = Locked(0)
        let device = ScriptedDevice(server: fixture.server) { _ in
            attempts.withLock { $0 += 1 }
            history.withLock { $0 = false }
            throw APIError.retryLater(after: 1)
        }
        let source = FakeHealthSource([Self.heartRate: [([FakeHealthSource.sample()], [])]])
        let engine = fixture.engine(source, device: device, permission: {
            UploadPermission(recent: true, history: history.withLock { $0 })
        })

        let stop = await fixture.stop { _ = try await engine.run() }

        #expect(stop == .waitingForWiFiOrPower)
        #expect(attempts.withLock { $0 } == 1)
    }

    @Test func aRetryAsksTheToggleAgain_TurnedOffMeanwhileNothingMoreGoes() async throws {
        withContextKeys()
        let enabled = Locked(true)
        let attempts = Locked(0)
        let device = ScriptedDevice(server: fixture.server) { batch in
            if batch.group == "location" {
                attempts.withLock { $0 += 1 }
                enabled.withLock { $0 = false }
                throw APIError.retryLater(after: 1)
            }
        }

        let report = try await fixture.engine(
            contextSource(allowed: { enabled.withLock { $0 } }), device: device
        ).run()

        #expect(attempts.withLock { $0 } == 1)
        // The device group had gone before; the location batch is dropped, and the rest of the sync goes on.
        #expect(fixture.server.batches.map(\.group) == ["device", "vitals"])
        #expect(report.uploaded == 2)
    }

    @Test(arguments: [true, false]) func aReplacedRunRetriesNothing(deletion: Bool) async throws {
        let held = Locked<SyncEngine?>(nil)
        let attempts = Locked(0)
        let page: ([HealthSample], [UUID]) = deletion ? ([], [UUID()]) : ([FakeHealthSource.sample()], [])
        let device = ScriptedDevice(server: fixture.server, refuseDeletes: deletion) { _ in
            throw APIError.retryLater(after: 1)
        } posted: {
            attempts.withLock { $0 += 1 }
            _ = held.withLock { $0 }?.lease.begin()
        }
        let engine = fixture.engine(FakeHealthSource([Self.heartRate: [page]]), device: device)
        held.withLock { $0 = engine }

        await #expect(throws: CancellationError.self) { try await engine.run() }

        #expect(attempts.withLock { $0 } == 1)
    }

    @Test func theAccountSwitchGoingOffMidRunSkipsOnlyContext() async throws {
        withContextKeys()
        let server = fixture.server
        // The owner turns context off while the sync runs: the new manifest lists no context keys, and the batch
        // sealed under the old one gets 409.
        let device = ScriptedDevice(server: server) { batch in
            if batch.group == "device" || batch.group == "location" {
                server.state.withLock {
                    $0.keys.groups["location"] = nil
                    $0.keys.groups["device"] = nil
                    $0.counter = 2
                }
                throw APIError.status(409)
            }
        }

        let report = try await fixture.engine(contextSource(), device: device).run()

        #expect(report.uploaded == 1)
        #expect(fixture.server.batches.map(\.group) == ["vitals"])
        #expect(pausedUntil != nil)
    }

    @Test func a409WhileTheContextKeysStayIsStillAConflict() async throws {
        withContextKeys()
        let device = ScriptedDevice(server: fixture.server) { batch in
            if batch.group == "location" {
                throw APIError.status(409)
            }
        }

        let stop = await fixture.stop { _ = try await fixture.engine(contextSource(), device: device).run() }

        #expect(stop == .conflict)
    }
}
