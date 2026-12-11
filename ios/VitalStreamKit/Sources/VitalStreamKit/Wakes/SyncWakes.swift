import Foundation

/// Background wakes into one door. Health updates, the refresh task and an unlock run a recent-only pass; the wakes
/// that arrive while one waits to start join it, and those that arrive while it runs add one more pass between them.
/// A wake that brings no time of its own holds the app awake while it runs (`holdTime`); when that time runs out, the
/// pass is cut short. Each pass, however many wakes it answered, is one entry in the wake log. A wake that finds the
/// iPhone locked waits a while in its own time for the unlock: HealthKit may wake the app at the unlock itself, a moment
/// before Health can be read, and iOS may suspend the app before the unlock notification reaches it.
@MainActor
public final class SyncWakes {
    /// Asks iOS for time for one wake and calls the closure when it runs out; returns what gives the time back.
    public typealias HoldTime = @MainActor (_ onExpiry: @escaping @MainActor () -> Void) -> @MainActor () -> Void

    /// How long a wake waits for the others HealthKit sends with it (one per observed type at a launch).
    public static let settle: Duration = .seconds(1)
    /// The longest a locked wake waits for the unlock, in seconds: well within HealthKit's limit for its completion.
    static let unlockWait: TimeInterval = 20
    /// Background time the wait leaves for the pass, in seconds.
    static let unlockMargin: TimeInterval = 5
    /// How often the wait looks again, besides being woken by the unlock.
    static let unlockPoll: Duration = .seconds(1)
    /// Polls between tries when Health is still locked although data protection has lifted: Health's database often
    /// opens several seconds later.
    static let retryGap = 3
    /// The most tries after the first pass that Health found locked.
    static let healthRetries = 5

    public let log: WakeLog
    private let coordinator: SyncCoordinator
    private let protectedDataAvailable: @MainActor () -> Bool
    private let holdTime: HoldTime
    private let wait: Deadline.Wait
    private let timeLeft: @MainActor () -> TimeInterval
    private let onLocked: @MainActor () -> Void
    private var current: Task<WakeOutcome, Never>?
    private var currentId: UUID?
    private var isRunning = false
    private var followUp = false
    /// One poll of a wait for the unlock; the unlock ends it early.
    private var unlockTick: Task<Void, Never>?
    private var timeIsUp = false
    /// A wake found the iPhone locked: the next unlock syncs.
    private(set) var skippedWhileLocked = false

    public init(
        coordinator: SyncCoordinator,
        log: WakeLog,
        protectedDataAvailable: @escaping @MainActor () -> Bool,
        holdTime: @escaping HoldTime = { _ in {} },
        wait: @escaping Deadline.Wait = { try await Task.sleep(for: $0) },
        timeLeft: @escaping @MainActor () -> TimeInterval = { .infinity },
        onLocked: @escaping @MainActor () -> Void = {}
    ) {
        self.coordinator = coordinator
        self.log = log
        self.protectedDataAvailable = protectedDataAvailable
        self.holdTime = holdTime
        self.wait = wait
        self.timeLeft = timeLeft
        self.onLocked = onLocked
    }

    /// Runs, or joins, the pass for `trigger` and returns how it ended.
    @discardableResult
    public func wake(_ trigger: WakeTrigger) async -> WakeOutcome {
        guard coordinator.isOn else {
            // One line for a run of them: a launch without consent sends one per observed type.
            if let last = log.entries.first, last.outcome == .syncOff {
                log.joined(last.id)
            } else {
                log.finish(log.begin(trigger), .syncOff)
            }
            return .syncOff
        }
        guard trigger.scope == .recentOnly else {
            return await runFull(trigger)
        }
        if let current, let id = currentId {
            log.joined(id)
            followUp = followUp || isRunning
            return await current.value
        }
        let id = log.begin(trigger)
        let task = Task { await recentOnly(trigger, id: id) }
        current = task
        currentId = id
        return await task.value
    }

    /// The iPhone was unlocked: a wake waiting for it goes on, or a sync skipped because it was locked runs now.
    public func protectedDataBecameAvailable() async {
        if let unlockTick {
            unlockTick.cancel()
            return
        }
        guard skippedWhileLocked || coordinator.stop == .healthLocked else {
            return
        }
        skippedWhileLocked = false
        await wake(.unlock)
    }

    private func recentOnly(_ trigger: WakeTrigger, id: UUID) async -> WakeOutcome {
        let giveBack = trigger.holdsOwnTime ? holdTime { [weak self] in self?.timeRanOut(id) } : nil
        defer {
            current = nil
            currentId = nil
            isRunning = false
            followUp = false
            timeIsUp = false
            giveBack?()
        }
        // HealthKit sends a launch's updates one per type, a moment apart.
        try? await wait(Self.settle)
        var outcome = await firstPass(id)
        while followUp, case .uploaded = outcome, !Task.isCancelled {
            followUp = false
            outcome = outcome.then(await pass())
        }
        log.finish(id, outcome)
        if outcome == .locked {
            onLocked()
        }
        return outcome
    }

    /// The first pass, after waiting for the unlock if the iPhone is locked. While Health finds it locked although data
    /// protection has lifted (as at the moment of the unlock), it tries again every `retryGap` polls, at most
    /// `healthRetries` times. All waits share one limit: at most `unlockWait`, and never into the last `unlockMargin`
    /// of the background time left.
    private func firstPass(_ id: UUID) async -> WakeOutcome {
        var ticks = Int(max(0, min(Self.unlockWait, timeLeft() - Self.unlockMargin)))
        if !protectedDataAvailable(), await waitForUnlock(&ticks) {
            log.unlocked(id)
        }
        guard !timeIsUp else {
            return .cutShort
        }
        var outcome = await pass()
        var tries = 0
        while outcome == .locked, tries < Self.healthRetries, await waitForUnlock(&ticks, atLeast: Self.retryGap) {
            tries += 1
            log.unlocked(id)
            outcome = await pass()
        }
        return outcome
    }

    /// Waits for the iPhone to be unlocked, looking every `unlockPoll` and woken early by the unlock, for at most
    /// `ticks` polls; returns whether it was. Waits `atLeast` polls first.
    private func waitForUnlock(_ ticks: inout Int, atLeast: Int = 1) async -> Bool {
        var polls = 0
        while ticks > 0, !timeIsUp {
            let tick = Task { [wait] in _ = try? await wait(Self.unlockPoll) }
            unlockTick = tick
            await tick.value
            unlockTick = nil
            ticks -= 1
            polls += 1
            if polls >= atLeast, !timeIsUp, protectedDataAvailable() {
                // The pass that runs now covers the wakes skipped before.
                skippedWhileLocked = false
                return true
            }
        }
        return false
    }

    /// One recent-only pass, unless the iPhone is locked: Health cannot be read then.
    private func pass() async -> WakeOutcome {
        guard protectedDataAvailable() else {
            skippedWhileLocked = true
            return .locked
        }
        isRunning = true
        let completed = await coordinator.sync(.recentOnly)
        let outcome = WakeOutcome.of(completed: completed, report: coordinator.settledReport, stop: coordinator.stop)
        if outcome == .locked {
            skippedWhileLocked = true
        }
        return outcome
    }

    /// A processing task: a full sync in the task's own time, which the task ends through `BackgroundSync.expire()`.
    private func runFull(_ trigger: WakeTrigger) async -> WakeOutcome {
        let id = log.begin(trigger)
        let completed = await coordinator.sync(trigger.scope)
        let outcome = WakeOutcome.of(completed: completed, report: coordinator.settledReport, stop: coordinator.stop)
        log.finish(id, outcome)
        return outcome
    }

    /// Noted first, while the app still runs: iOS may suspend it before the pass has unwound.
    private func timeRanOut(_ id: UUID) {
        log.finish(id, .cutShort)
        followUp = false
        timeIsUp = true
        unlockTick?.cancel()
        coordinator.cancel()
    }
}
