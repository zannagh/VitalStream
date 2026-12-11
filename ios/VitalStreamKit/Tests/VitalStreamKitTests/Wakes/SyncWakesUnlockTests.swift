import Foundation
import Testing
@testable import VitalStreamKit

/// A wake that finds the iPhone locked waits in its own time for the unlock, as HealthKit may wake the app at the unlock
/// itself, a moment before Health can be read.
@MainActor
struct SyncWakesUnlockTests {
    let engine = StubSync()
    let coordinator: SyncCoordinator
    let log = WakeLog(defaults: nil)
    let unlocked = Locked(false)
    /// Every wait the wake asked for, the settle first.
    let waits = Locked<[Duration]>([])
    let time = HeldTime()
    let lockedCalls = Locked(0)

    init() {
        coordinator = SyncCoordinator(engine: engine, owner: StubOwner())
    }

    private func wakes(
        timeLeft: TimeInterval = .infinity,
        wait: @escaping Deadline.Wait = { _ in }
    ) -> SyncWakes {
        SyncWakes(
            coordinator: coordinator, log: log, protectedDataAvailable: { [unlocked] in unlocked.withLock { $0 } },
            holdTime: time.hold,
            wait: { [waits] duration in
                waits.withLock { $0.append(duration) }
                try await wait(duration)
            },
            timeLeft: { timeLeft },
            onLocked: { [lockedCalls] in lockedCalls.withLock { $0 += 1 } })
    }

    private var polls: Int {
        waits.withLock { $0.count } - 1
    }

    @Test func anUnlockDuringTheWaitUploadsAndIsLogged() async {
        engine.upload(2)
        let wakes = wakes(wait: { [waits, unlocked] _ in
            if waits.withLock({ $0.count }) == 4 {
                unlocked.withLock { $0 = true }
            }
        })
        #expect(await wakes.wake(.observer) == .uploaded(2))
        #expect(polls == 3)
        #expect(engine.scopes == [.recentOnly])
        #expect(log.entries.count == 1)
        #expect(log.entries.first?.status == "Uploaded 2 after unlock")
        #expect(lockedCalls.withLock { $0 } == 0)
        #expect(!wakes.skippedWhileLocked)
        #expect(time.givenBack == 1)
    }

    @Test func aPhoneThatStaysLockedEndsLockedWithinTheLimit() async {
        let wakes = wakes()
        #expect(await wakes.wake(.observer) == .locked)
        #expect(polls == Int(SyncWakes.unlockWait))
        // Settle and wait together end well before HealthKit's observer completion is due (25 s in the app).
        let waited = waits.withLock { $0 }.reduce(Duration.zero, +)
        #expect(waited <= .seconds(21))
        #expect(engine.runs == 0)
        #expect(log.entries.first?.status == "iPhone locked")
        #expect(lockedCalls.withLock { $0 } == 1)
        #expect(wakes.skippedWhileLocked)
    }

    @Test func aPassThatHealthFindsLockedIsRetriedUntilHealthOpens() async {
        unlocked.withLock { $0 = true }
        engine.fail(with: .healthLocked)
        engine.upload(4)
        // Health opens before the third try, two gaps after the first.
        let opens = 1 + 2 * SyncWakes.retryGap
        let wakes = wakes(wait: { [waits, engine] _ in
            if waits.withLock({ $0.count }) == opens {
                engine.fail(with: nil)
            }
        })
        #expect(await wakes.wake(.observer) == .uploaded(4))
        #expect(engine.runs == 3)
        #expect(polls == 2 * SyncWakes.retryGap)
        #expect(log.entries.first?.status == "Uploaded 4 after unlock")
        #expect(lockedCalls.withLock { $0 } == 0)
    }

    @Test func theRetryUsesWhatIsLeftOfTheSameWait() async {
        engine.fail(with: .healthLocked)
        // Data protection lifts 5 polls before the end and Health stays locked: one retry fits, a second does not.
        let lifts = 1 + Int(SyncWakes.unlockWait) - 5
        let wakes = wakes(wait: { [waits, unlocked] _ in
            if waits.withLock({ $0.count }) == lifts {
                unlocked.withLock { $0 = true }
            }
        })
        #expect(await wakes.wake(.observer) == .locked)
        #expect(polls == Int(SyncWakes.unlockWait))
        #expect(engine.runs == 2)
        #expect(lockedCalls.withLock { $0 } == 1)
    }

    @Test func aHealthThatStaysLockedGivesUpWithinTheLimit() async {
        unlocked.withLock { $0 = true }
        engine.fail(with: .healthLocked)
        let wakes = wakes()
        #expect(await wakes.wake(.observer) == .locked)
        #expect(engine.runs == 1 + SyncWakes.healthRetries)
        #expect(polls == SyncWakes.healthRetries * SyncWakes.retryGap)
        #expect(polls <= Int(SyncWakes.unlockWait))
        #expect(lockedCalls.withLock { $0 } == 1)
    }

    @Test func theWaitLeavesTheLastBackgroundSecondsForThePass() async {
        let wakes = wakes(timeLeft: 12)
        #expect(await wakes.wake(.refresh) == .locked)
        #expect(polls == 7)
    }

    @Test func theUnlockNotificationEndsTheWaitAtOnce() async {
        engine.upload(1)
        let wakes = wakes(wait: { [waits] _ in
            guard waits.withLock({ $0.count }) > 1 else {
                return
            }
            while !Task.isCancelled {
                await Task.yield()
            }
            throw CancellationError()
        })
        let run = Task { await wakes.wake(.observer) }
        while waits.withLock({ $0.count }) < 2 {
            await Task.yield()
        }
        unlocked.withLock { $0 = true }
        await wakes.protectedDataBecameAvailable()
        #expect(await run.value == .uploaded(1))
        #expect(polls == 1)
        // The unlock did not start a wake of its own.
        #expect(log.entries.map(\.trigger) == [.observer])
        #expect(log.entries.first?.wakes == 1)
    }

    @Test func timeRunningOutDuringTheWaitRunsNoPass() async {
        let wakes = wakes(wait: { [waits] _ in
            guard waits.withLock({ $0.count }) > 1 else {
                return
            }
            while !Task.isCancelled {
                await Task.yield()
            }
            throw CancellationError()
        })
        let run = Task { await wakes.wake(.observer) }
        while waits.withLock({ $0.count }) < 2 {
            await Task.yield()
        }
        unlocked.withLock { $0 = true }
        time.expire()
        #expect(await run.value == .cutShort)
        #expect(engine.runs == 0)
        #expect(log.entries.first?.status == "Cut short")
    }

    @Test func aLockedWakeAsksForARefreshSoon() {
        let scheduler = StubScheduler()
        let background = BackgroundSync(coordinator: coordinator, scheduler: scheduler, now: { PairingFixtures.now })
        background.scheduleRefreshSoon()
        #expect(scheduler.requests.map(\.kind) == [.refresh])
        #expect(scheduler.requests.first?.earliest == PairingFixtures.now.addingTimeInterval(300))
    }
}
