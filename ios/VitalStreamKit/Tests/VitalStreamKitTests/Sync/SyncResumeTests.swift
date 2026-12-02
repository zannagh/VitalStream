import Foundation
import Testing
@testable import VitalStreamKit

/// While the app is open, a sync that stopped for a reason that passes goes on by itself.
@MainActor
struct SyncResumeTests {
    @Test(.timeLimit(.minutes(1)), arguments: [
        (SyncStop.limitReached(until: PairingFixtures.now.addingTimeInterval(600)), Duration.seconds(601)),
        (SyncStop.serverBusy, .seconds(30)),
        (SyncStop.offline, .seconds(30)),
    ])
    func itGoesOnAfterThePause(stop: SyncStop, delay: Duration) async {
        let engine = StubSync()
        engine.fail(with: stop)
        let coordinator = SyncCoordinator(engine: engine, owner: StubOwner(), now: { PairingFixtures.now })
        let waits = Locked<[Duration]>([])
        coordinator.startForeground(every: .seconds(300)) { wait in
            guard wait != .seconds(300) else {
                try await Task.sleep(for: .seconds(3600))
                return
            }
            waits.withLock { $0.append(wait) }
            engine.fail(with: nil)
        }
        await engine.waitForRuns(2)
        while coordinator.isSyncing {
            await Task.yield()
        }
        coordinator.stopForeground()
        #expect(waits.withLock { $0 } == [delay])
        #expect(coordinator.stop == nil && engine.runs == 2)
    }

    @Test func itDoesNotGoOnInTheBackground() async {
        let engine = StubSync()
        engine.fail(with: .serverBusy)
        let coordinator = SyncCoordinator(engine: engine, owner: StubOwner())
        #expect(!(await coordinator.sync()))
        for _ in 0..<50 {
            await Task.yield()
        }
        #expect(engine.runs == 1)
    }

    @Test func theDelayGrowsUpToTheRegularInterval() {
        let delays = (1...6).map { SyncStop.offline.resumeDelay(failures: $0, now: PairingFixtures.now) }
        #expect(delays == [30, 60, 120, 240, 300, 300].map { .seconds($0) })
        #expect(SyncStop.unpaired.resumeDelay(failures: 1, now: PairingFixtures.now) == nil)
    }
}
