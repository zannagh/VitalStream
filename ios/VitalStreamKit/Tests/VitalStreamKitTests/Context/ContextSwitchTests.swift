import Foundation
import Testing
@testable import VitalStreamKit

/// The report of the account's context switch: only the current run may apply it, and it holds a sync up 10 s at most.
@Suite struct ContextSwitchTests {
    private let fixture = try! SyncFixture()

    private func engine(
        device: (any DeviceRequesting)? = nil,
        contextWait: @escaping Deadline.Wait = { try await Task.sleep(for: $0) },
        report: @escaping @Sendable (ContextSwitchReport) async -> Void
    ) -> SyncEngine {
        SyncEngine(
            store: fixture.store, device: device ?? fixture.server, source: FakeHealthSource([:]),
            states: fixture.states, now: { FakeSyncServer.now }, onContextAllowed: report, contextWait: contextWait,
            phoneKeys: fixture.phoneKeys, wait: { _ in })
    }

    @Test func aRunReplacedDuringTheManifestRequestReportsNothing() async throws {
        let reports = Locked(0)
        let held = Locked<SyncEngine?>(nil)
        let device = ReplacingDevice(server: fixture.server) { _ = held.withLock { $0 }?.lease.begin() }
        let engine = engine(device: device) { _ in reports.withLock { $0 += 1 } }
        held.withLock { $0 = engine }

        await #expect(throws: CancellationError.self) { try await engine.run() }

        #expect(reports.withLock { $0 } == 0)
    }

    @Test(.timeLimit(.minutes(1))) func aReportThatNeverReturnsHoldsTheSyncUpTenSecondsAtMost() async throws {
        let waited = Locked(Duration.zero)
        let engine = engine(contextWait: { tick in waited.withLock { $0 += tick } }) { _ in
            await withCheckedContinuation { (_: CheckedContinuation<Void, Never>) in }
        }

        _ = try await engine.run()

        #expect(waited.withLock { $0 } == .seconds(10))
    }

    @Test func aReportAppliedInTimeTakesEffect() async throws {
        let applied = Locked<[Bool]>([])
        let engine = engine { report in report.apply { applied.withLock { $0.append(report.allowed) } } }

        _ = try await engine.run()

        #expect(applied.withLock { $0 } == [false])
    }

    @Test func aRunReplacedAfterTheCheckAppliesNothing() async throws {
        let applied = Locked(0)
        let held = Locked<SyncEngine?>(nil)
        let engine = engine { report in
            _ = held.withLock { $0 }?.lease.begin()
            report.apply { applied.withLock { $0 += 1 } }
        }
        held.withLock { $0 = engine }

        await #expect(throws: CancellationError.self) { try await engine.run() }

        #expect(applied.withLock { $0 } == 0)
    }

    @Test func aReportArrivingAfterTheUnpairingAppliesNothing() async throws {
        let applied = Locked(0)
        let store = fixture.store
        let engine = engine { report in
            try? store.delete(.pairing)
            report.apply { applied.withLock { $0 += 1 } }
        }

        _ = await fixture.stop { _ = try await engine.run() }

        #expect(applied.withLock { $0 } == 0)
    }

    @Test(arguments: [true, false]) func anOffIsStoredBeforeTheMainActorIsAskedFor(listed: Bool) async throws {
        if listed {
            fixture.change { $0.keys.groups["location"] = .init(); $0.keys.groups["device"] = .init() }
        }
        let steps = Locked<[String]>([])
        let engine = engine { report in
            await report.apply(
                storeOff: { steps.withLock { $0.append("stored off") } },
                storeOn: { steps.withLock { $0.append("stored on") } },
                matchStored: { steps.withLock { $0.append("matched") } })
        }

        _ = try await engine.run()

        #expect(steps.withLock { $0 } == [listed ? "stored on" : "stored off", "matched"])
    }

    /// The main thread got to it only after the run had gone on: nothing is stored any more, what records still follows.
    @Test func aLateStepStillBringsRecordingInLine() async throws {
        let late = Locked<ContextSwitchReport?>(nil)
        let engine = engine { report in late.withLock { $0 = report } }
        _ = try await engine.run()
        let steps = Locked<[String]>([])
        let report = try #require(late.withLock { $0 })

        await report.apply(
            storeOff: { steps.withLock { $0.append("stored off") } },
            storeOn: { steps.withLock { $0.append("stored on") } },
            matchStored: { steps.withLock { $0.append("matched") } })

        #expect(steps.withLock { $0 } == ["matched"])
    }

    /// A point that passed its check just before the "off" was stored, saved after the first erase.
    @Test(arguments: [true, false]) func aPointSavedBehindTheOffIsErasedWhenRecordingIsBroughtInLine(listed: Bool) async throws {
        if listed {
            fixture.change { $0.keys.groups["location"] = .init(); $0.keys.groups["device"] = .init() }
        }
        let log = MemoryContextLog()
        let allows = Locked(true)
        let engine = engine { report in
            await report.apply(
                storeOff: {
                    allows.withLock { $0 = false }
                    log.wipe()
                    log.record(ContextTests.place())
                },
                storeOn: { log.record(ContextTests.place()) },
                matchStored: { log.wipeUnlessAllowed(allows.withLock { $0 }) })
        }

        _ = try await engine.run()

        #expect(log.events(of: ContextEvent.locationType, after: 0, limit: 10).count == (listed ? 1 : 0))
    }

    @Test(.timeLimit(.minutes(1))) func aReportDelayedPastTheBoundAppliesNothing() async throws {
        let late = Locked<ContextSwitchReport?>(nil)
        let engine = engine(contextWait: { _ in
            // The bound passes only once the report is under way.
            while late.withLock({ $0 }) == nil {
                await Task.yield()
            }
        }) { report in
            late.withLock { $0 = report }
            await withCheckedContinuation { (_: CheckedContinuation<Void, Never>) in }
        }

        _ = try await engine.run()
        let applied = Locked(0)
        late.withLock { $0 }?.apply { applied.withLock { $0 += 1 } }

        #expect(applied.withLock { $0 } == 0)
    }
}

/// The fake server, doing `onManifest` when the manifest is asked for.
private struct ReplacingDevice: DeviceRequesting {
    let server: FakeSyncServer
    let onManifest: @Sendable () -> Void

    func send(_ path: String, method: String, body: Data?) async throws -> Data {
        if method == "GET" {
            onManifest()
        }
        return try await server.send(path, method: method, body: body)
    }
}
