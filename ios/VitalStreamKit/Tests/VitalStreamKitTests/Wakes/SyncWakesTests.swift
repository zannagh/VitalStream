import Foundation
import Testing
@testable import VitalStreamKit

@MainActor
struct SyncWakesTests {
    let engine = StubSync()
    let coordinator: SyncCoordinator
    let log = WakeLog(defaults: nil)
    let settleOpen = Locked(true)
    let unlocked = Locked(true)
    let time = HeldTime()

    init() {
        coordinator = SyncCoordinator(engine: engine, owner: StubOwner())
    }

    private func wakes() -> SyncWakes {
        SyncWakes(
            coordinator: coordinator, log: log, protectedDataAvailable: { [unlocked] in unlocked.withLock { $0 } },
            holdTime: time.hold, wait: { [settleOpen] _ in
                while !settleOpen.withLock({ $0 }) {
                    await Task.yield()
                }
            })
    }

    @Test func aBurstOfHealthUpdatesRunsOneRecentOnlyPass() async {
        settleOpen.withLock { $0 = false }
        engine.upload(3)
        let wakes = wakes()
        let tasks = (0..<20).map { _ in Task { await wakes.wake(.observer) } }
        while log.entries.first?.wakes != 20 {
            await Task.yield()
        }
        settleOpen.withLock { $0 = true }
        for task in tasks {
            #expect(await task.value == .uploaded(3))
        }
        #expect(engine.scopes == [.recentOnly])
        #expect(log.entries.count == 1)
        #expect(log.entries.first?.outcome == .uploaded(3))
        #expect(time.holds == 1 && time.givenBack == 1)
    }

    @Test func updatesDuringAPassAddExactlyOneMore() async {
        engine.upload(2)
        engine.hold()
        let wakes = wakes()
        let first = Task { await wakes.wake(.observer) }
        await engine.waitForRuns(1)
        let late = (0..<5).map { _ in Task { await wakes.wake(.observer) } }
        while log.entries.first?.wakes != 6 {
            await Task.yield()
        }
        engine.release()
        #expect(await first.value == .uploaded(4))
        for task in late {
            #expect(await task.value == .uploaded(4))
        }
        #expect(engine.scopes == [.recentOnly, .recentOnly])
        #expect(log.entries.map(\.outcome) == [.uploaded(4)])
    }

    @Test func aLockedPhoneIsSkippedAndTheUnlockSyncs() async {
        unlocked.withLock { $0 = false }
        let wakes = wakes()
        #expect(await wakes.wake(.observer) == .locked)
        #expect(engine.runs == 0)
        unlocked.withLock { $0 = true }
        await wakes.protectedDataBecameAvailable()
        #expect(engine.scopes == [.recentOnly])
        #expect(log.entries.map(\.trigger) == [.unlock, .observer])
        #expect(log.entries.map(\.outcome) == [.uploaded(0), .locked])
        // Nothing was skipped since: another unlock does not sync.
        await wakes.protectedDataBecameAvailable()
        #expect(engine.runs == 1)
    }

    @Test func aPassThatHealthFindsLockedSyncsAtTheUnlock() async {
        engine.fail(with: .healthLocked)
        let wakes = wakes()
        #expect(await wakes.wake(.observer) == .locked)
        // The wake retried while its wait lasted.
        #expect(engine.runs == 1 + SyncWakes.healthRetries)
        engine.fail(with: nil)
        await wakes.protectedDataBecameAvailable()
        #expect(engine.runs == 2 + SyncWakes.healthRetries)
    }

    @Test func timeRunningOutCutsThePassShortAndIsLoggedAtOnce() async {
        engine.hold()
        let wakes = wakes()
        let run = Task { await wakes.wake(.observer) }
        await engine.waitForRuns(1)
        time.expire()
        #expect(log.entries.first?.outcome == .cutShort)
        engine.release()
        #expect(await run.value == .cutShort)
        #expect(log.entries.first?.outcome == .cutShort)
        #expect(time.givenBack == 1)
    }

    @Test func nothingRunsWhileSyncingIsOff() async {
        let off = SyncCoordinator(engine: engine, owner: StubOwner(), isEnabled: { false })
        let wakes = SyncWakes(coordinator: off, log: log, protectedDataAvailable: { true }, holdTime: time.hold)
        #expect(await wakes.wake(.observer) == .syncOff)
        #expect(await wakes.wake(.observer) == .syncOff)
        #expect(engine.runs == 0 && time.holds == 0)
        #expect(log.entries.map(\.outcome) == [.syncOff])
        #expect(log.entries.first?.wakes == 2)
    }

    @Test func theRefreshTaskRunsRecentOnlyAndProcessingRunsEverythingInTheirOwnTime() async {
        let background = BackgroundSync(
            coordinator: coordinator, wakes: wakes(), scheduler: StubScheduler(), now: { PairingFixtures.now })
        #expect(await background.run(.refresh))
        #expect(await background.run(.processing))
        #expect(engine.scopes == [.recentOnly, .full])
        #expect(log.entries.map(\.trigger) == [.processing, .refresh])
        #expect(time.holds == 0)
    }
}
