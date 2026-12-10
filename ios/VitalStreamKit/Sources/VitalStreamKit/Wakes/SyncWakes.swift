import Foundation

/// Background wakes into one door. Health updates, the refresh task and an unlock run a recent-only pass; the wakes
/// that arrive while one waits to start join it, and those that arrive while it runs add one more pass between them.
/// A wake that brings no time of its own holds the app awake while it runs (`holdTime`); when that time runs out, the
/// pass is cut short. Each pass, however many wakes it answered, is one entry in the wake log.
@MainActor
public final class SyncWakes {
    /// Asks iOS for time for one wake and calls the closure when it runs out; returns what gives the time back.
    public typealias HoldTime = @MainActor (_ onExpiry: @escaping @MainActor () -> Void) -> @MainActor () -> Void

    /// How long a wake waits for the others HealthKit sends with it (one per observed type at a launch).
    public static let settle: Duration = .seconds(1)

    public let log: WakeLog
    private let coordinator: SyncCoordinator
    private let protectedDataAvailable: @MainActor () -> Bool
    private let holdTime: HoldTime
    private let wait: Deadline.Wait
    private var current: Task<WakeOutcome, Never>?
    private var currentId: UUID?
    private var isRunning = false
    private var followUp = false
    /// A wake found the iPhone locked: the next unlock syncs.
    private(set) var skippedWhileLocked = false

    public init(
        coordinator: SyncCoordinator,
        log: WakeLog,
        protectedDataAvailable: @escaping @MainActor () -> Bool,
        holdTime: @escaping HoldTime = { _ in {} },
        wait: @escaping Deadline.Wait = { try await Task.sleep(for: $0) }
    ) {
        self.coordinator = coordinator
        self.log = log
        self.protectedDataAvailable = protectedDataAvailable
        self.holdTime = holdTime
        self.wait = wait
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

    /// The iPhone was unlocked: a sync skipped because it was locked runs now.
    public func protectedDataBecameAvailable() async {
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
            giveBack?()
        }
        // HealthKit sends a launch's updates one per type, a moment apart.
        try? await wait(Self.settle)
        var outcome = await pass()
        while followUp, case .uploaded = outcome, !Task.isCancelled {
            followUp = false
            outcome = outcome.then(await pass())
        }
        log.finish(id, outcome)
        return outcome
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
        coordinator.cancel()
    }
}
