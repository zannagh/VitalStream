import Foundation
import Testing
@testable import VitalStreamKit

@MainActor
struct SyncCoordinatorTests {
    let engine = StubSync()
    let owner = StubOwner()
    let notifier = StubNotifier()
    let coordinator: SyncCoordinator

    init() {
        coordinator = SyncCoordinator(engine: engine, owner: owner, notifier: notifier)
    }

    @Test func triggersNeverOverlapAndALateOneRunsAgain() async {
        engine.hold()
        let first = Task { await coordinator.sync() }
        await engine.waitForRuns(1)
        let others = (0..<5).map { _ in Task { await coordinator.sync() } }
        for _ in 0..<50 {
            await Task.yield()
        }
        engine.release()
        #expect(await first.value)
        for task in others {
            #expect(await task.value)
        }
        #expect(engine.maxConcurrent == 1)
        #expect(engine.runs == 2)
        #expect(!coordinator.isSyncing)
    }

    @Test func aTriggerThatArrivesWhileASyncStopsWaitingStillRunsAgain() async {
        engine.hold()
        engine.fail(with: .waitingForWiFiOrPower)
        let first = Task { await coordinator.sync() }
        await engine.waitForRuns(1)
        let late = Task { await coordinator.sync() }
        for _ in 0..<50 {
            await Task.yield()
        }
        engine.fail(with: nil)
        engine.release()
        _ = await first.value
        _ = await late.value
        #expect(engine.runs == 2)
        #expect(coordinator.stop == nil)
    }

    @Test func aTriggerThatArrivesAfterACancelStillRuns() async {
        engine.hold()
        let first = Task { await coordinator.sync() }
        await engine.waitForRuns(1)
        coordinator.cancel()
        let late = Task { await coordinator.sync() }
        for _ in 0..<50 {
            await Task.yield()
        }
        engine.release()
        _ = await first.value
        _ = await late.value
        #expect(engine.runs == 2)
    }

    @Test func syncNowEndsAPauseFirst() async {
        #expect(await coordinator.syncNow())
        #expect(engine.pauseCleared == 1)
        #expect(engine.runs == 1)
        #expect(await coordinator.sync())
        #expect(engine.pauseCleared == 1)
    }

    @Test func nothingSyncsBeforeTheOwnerTurnedItOn() async {
        let disabled = SyncCoordinator(engine: engine, owner: owner, isEnabled: { false })
        #expect(await disabled.sync())
        #expect(engine.runs == 0)
    }

    @Test func aKeyStopIsAnnouncedOnce() async {
        engine.fail(with: .manifestRefused(.brokenChain))
        #expect(!(await coordinator.sync()))
        await coordinator.sync()
        #expect(coordinator.stop == .manifestRefused(.brokenChain))
        #expect(notifier.stops.withLock { $0.count } == 1)
    }

    @Test func confirmingAKeyChangeNeedsTheOwner() async {
        let change = KeyChange(pinnedFingerprint: Data([1]), newFingerprint: Data([2]))
        engine.fail(with: .confirmationRequired(change))
        await coordinator.sync()
        owner.allows = false
        await coordinator.confirmKeyChange()
        #expect(engine.confirmed.isEmpty)
        owner.allows = true
        engine.fail(with: nil)
        await coordinator.confirmKeyChange()
        #expect(engine.confirmed == [change])
        #expect(coordinator.stop == nil)
    }

    @Test func theForegroundSyncsAtOnceAndOnEveryTick() async {
        let ticks = Locked(0)
        coordinator.startForeground(every: .seconds(300)) { interval in
            #expect(interval == .seconds(300))
            if ticks.withLock({ $0 += 1; return $0 }) == 3 {
                throw CancellationError()
            }
        }
        await engine.waitForRuns(3)
        coordinator.stopForeground()
        #expect(engine.runs == 3)
    }

    @Test func aBackgroundTaskSchedulesTheNextOneAndStopsWhenItExpires() async {
        let scheduler = StubScheduler()
        let background = BackgroundSync(coordinator: coordinator, scheduler: scheduler, now: { PairingFixtures.now })
        engine.hold()
        let run = Task { await background.run(.refresh) }
        await engine.waitForRuns(1)
        #expect(scheduler.requests.map(\.kind) == [.refresh])
        #expect(scheduler.requests.first?.earliest == PairingFixtures.now.addingTimeInterval(900))
        background.expire()
        engine.release()
        #expect(!(await run.value))
    }

    @Test func unpairingWithdrawsEveryScheduledRun() {
        let scheduler = StubScheduler()
        let background = BackgroundSync(coordinator: coordinator, scheduler: scheduler, now: { PairingFixtures.now })
        background.scheduleAll()
        background.cancelAll()
        #expect(scheduler.cancelled)
    }

    @Test func unpairingStopsTheTimerTheRunningSyncTheScheduleAndHealth() async {
        let scheduler = StubScheduler()
        let background = BackgroundSync(coordinator: coordinator, scheduler: scheduler, now: { PairingFixtures.now })
        let healthStopped = Locked(false)
        let shutdown = SyncShutdown(
            coordinator: coordinator, background: background, stopHealth: { healthStopped.withLock { $0 = true } })
        engine.hold()
        coordinator.startForeground(every: .seconds(300)) { _ in try await Task.sleep(for: .seconds(300)) }
        await engine.waitForRuns(1)
        await shutdown.run()
        engine.release()
        for _ in 0..<50 {
            await Task.yield()
        }
        #expect(scheduler.cancelled && healthStopped.withLock { $0 })
        #expect(engine.runs == 1)
        // The timer is gone: starting it again is possible and runs a sync at once.
        coordinator.startForeground(every: .seconds(300)) { _ in throw CancellationError() }
        await engine.waitForRuns(2)
        coordinator.stopForeground()
    }

    @Test func processingWaitsLongerOnceHistoryIsComplete() async {
        let background = BackgroundSync(
            coordinator: coordinator, scheduler: StubScheduler(), now: { PairingFixtures.now })
        let before = background.request(for: .processing)
        #expect(before.earliest == PairingFixtures.now.addingTimeInterval(900))
        engine.completed(at: PairingFixtures.now)
        await coordinator.sync()
        let after = background.request(for: .processing)
        #expect(after.earliest == PairingFixtures.now.addingTimeInterval(12 * 3600))
        #expect(after.requiresNetwork && !after.requiresPower)
    }
}

@MainActor
struct SyncCoordinatorScopeTests {
    let engine = StubSync()

    @Test func aWiderTriggerThatJoinsARecentOnlySyncRunsItAgainInFull() async {
        let coordinator = SyncCoordinator(engine: engine, owner: StubOwner())
        engine.upload(2)
        engine.hold()
        let first = Task { await coordinator.sync(.recentOnly) }
        await engine.waitForRuns(1)
        let others = [SyncScope.recentOnly, .full, .recentOnly].map { scope in Task { await coordinator.sync(scope) } }
        for _ in 0..<50 {
            await Task.yield()
        }
        engine.release()
        #expect(await first.value)
        for task in others {
            #expect(await task.value)
        }
        #expect(engine.scopes == [.recentOnly, .full])
        #expect(coordinator.settledReport.uploaded == 4)
    }
}
