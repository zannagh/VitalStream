import Foundation
import Testing
@testable import VitalStreamKit

/// A sync that gets nowhere: it ends, says why, and "Sync now" starts a fresh one.
@MainActor
struct StuckSyncTests {
    let engine = HangingSync()
    let owner = StubOwner()

    private func coordinator(_ watchdog: SyncWatchdog) -> SyncCoordinator {
        SyncCoordinator(engine: engine, owner: owner, watchdog: watchdog, now: { PairingFixtures.now })
    }

    /// Ticks come at once; only the grace is real time, and short.
    private func quick(stalledTicks: Int, stuckTicks: Int = 2) -> SyncWatchdog {
        SyncWatchdog(
            tick: .milliseconds(1), stalledTicks: stalledTicks, stuckTicks: stuckTicks, grace: .milliseconds(5))
    }

    @Test(.timeLimit(.minutes(1))) func theWatchdogEndsARunThatNeverReturns() async {
        engine.hang()
        engine.activity.enter(.recent)
        let coordinator = coordinator(quick(stalledTicks: 3))
        #expect(!(await coordinator.sync()))
        #expect(coordinator.stop == .stalled(.recent))
        #expect(coordinator.lastError == LastSyncError(
            text: SyncStop.stalled(.recent).explanation, date: PairingFixtures.now))
        #expect(!coordinator.isSyncing)
        engine.unhang()
        #expect(await coordinator.sync())
        #expect(coordinator.stop == nil && coordinator.lastError == nil)
    }

    @Test(.timeLimit(.minutes(1))) func syncNowReplacesAStuckRun() async {
        engine.hang()
        let coordinator = coordinator(quick(stalledTicks: 1_000_000))
        let stuck = Task { await coordinator.sync() }
        await engine.waitForRuns(1)
        while coordinator.idleTicks < 2 {
            await Task.yield()
        }
        engine.unhang()
        #expect(await coordinator.syncNow())
        #expect(!(await stuck.value))
        #expect(engine.runs == 2)
        #expect(!coordinator.isSyncing && coordinator.stop == nil)
    }

    @Test(.timeLimit(.minutes(1))) func syncNowJoinsARunThatMakesProgress() async {
        engine.hang()
        let coordinator = coordinator(SyncWatchdog(tick: .seconds(3600)))
        let running = Task { await coordinator.sync() }
        await engine.waitForRuns(1)
        let joined = Task { await coordinator.syncNow() }
        for _ in 0..<50 {
            await Task.yield()
        }
        #expect(engine.runs == 1)
        engine.unhang()
        engine.resumeHung()
        #expect(await running.value)
        #expect(await joined.value)
        #expect(engine.runs == 2)
    }

    @Test(.timeLimit(.minutes(1))) func aCancelledRunThatIgnoresItStillEnds() async {
        engine.hang()
        let coordinator = coordinator(quick(stalledTicks: 1_000_000))
        let running = Task { await coordinator.sync() }
        await engine.waitForRuns(1)
        coordinator.cancel()
        engine.unhang()
        // Asked while the old run ends: it gets a run of its own.
        #expect(await coordinator.sync())
        #expect(!(await running.value))
        #expect(engine.runs == 2)
    }

    @Test(.timeLimit(.minutes(1))) func progressKeepsTheWatchdogQuiet() async {
        let activity = SyncActivity()
        let watchdog = SyncWatchdog(tick: .zero, stalledTicks: 3, wait: { _ in })
        let ticks = Locked(0)
        let stalled = await watchdog.stalls(activity) { _ in
            if ticks.withLock({ $0 += 1; return $0 }) < 20 {
                activity.step()
            }
        }
        #expect(stalled)
        #expect(ticks.withLock { $0 } >= 22)
    }

    @Test func theLastErrorSurvivesARestart() async throws {
        let name = "stuck-sync-\(UUID().uuidString)"
        let defaults = try #require(UserDefaults(suiteName: name))
        defer { defaults.removePersistentDomain(forName: name) }
        LastSyncError(text: "Made up.", date: PairingFixtures.now).save(defaults)
        let coordinator = SyncCoordinator(engine: engine, owner: owner, defaults: defaults)
        coordinator.loadSaved()
        #expect(coordinator.lastError?.text == "Made up.")
        #expect(await coordinator.sync())
        coordinator.loadSaved()
        #expect(coordinator.lastError == nil)
    }

    @Test func theStatusSaysWhatTheSyncWaitsFor() {
        func label(_ stop: SyncStop) -> String {
            SyncSummary.make(isOnline: true, isSyncing: false, stop: stop, hasCompleted: true).label
        }
        #expect(label(.waitingForWiFiOrPower) == "Waiting for Wi-Fi or power")
        #expect(label(.limitReached(until: PairingFixtures.now)) == "Paused")
        #expect(label(.healthLocked) == "Waiting for unlock")
        #expect(label(.stalled(.recent)) == "Sync got stuck")
        let running = SyncSummary.make(
            isOnline: true, isSyncing: true, phase: .history, stop: nil, hasCompleted: true)
        #expect(running.detail.hasPrefix("Syncing history"))
    }
}
