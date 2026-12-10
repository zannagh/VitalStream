import Foundation
import Observation

/// The one door to the sync. Every trigger (observer, background task, foreground, timer, button) goes through
/// `sync()`, so two syncs never overlap or upload the same page twice.
@MainActor
@Observable
public final class SyncCoordinator {
    public private(set) var isSyncing = false
    /// The step the running sync is in.
    public private(set) var phase: CrashPhase?
    /// The running sync got nowhere for long: "Sync now" replaces it.
    public private(set) var isStuck = false
    /// Why the last failed sync failed; nil once one completed.
    public private(set) var lastError: LastSyncError?
    /// Why the last sync stopped; nil after a complete one.
    public private(set) var stop: SyncStop?
    public private(set) var report: SyncReport?
    /// What the last sync did over all its runs, including the ones that triggers arriving meanwhile added.
    public private(set) var settledReport = SyncReport()
    public private(set) var lastCompleted: Date?
    /// When each type last sent something.
    public private(set) var lastSeen: [String: Date] = [:]

    @ObservationIgnored private let engine: any SyncRunning
    @ObservationIgnored private let owner: any OwnerAuthenticating
    @ObservationIgnored private let notifier: (any SyncNotifying)?
    @ObservationIgnored private let isEnabled: @MainActor () -> Bool
    @ObservationIgnored private var current: Task<Bool, Never>?
    /// What a trigger that joined the running sync asks for once it ends; nil when none joined.
    @ObservationIgnored private var again: SyncScope?
    /// Watchdog ticks since the running sync last got anywhere.
    @ObservationIgnored private(set) var idleTicks = 0
    @ObservationIgnored private let watchdog: SyncWatchdog
    @ObservationIgnored private let defaults: UserDefaults?
    @ObservationIgnored private let now: @Sendable () -> Date
    @ObservationIgnored private var timer: Task<Void, Never>?
    /// Goes on by itself after a stop that ends by itself, while the app is open (`timer`).
    @ObservationIgnored private var resume: Task<Void, Never>?
    @ObservationIgnored private var resumeWait: Deadline.Wait = { try await Task.sleep(for: $0) }
    @ObservationIgnored private var failures = 0

    /// `isEnabled` says whether the owner has turned syncing on for the current pairing.
    public init(
        engine: any SyncRunning,
        owner: any OwnerAuthenticating,
        notifier: (any SyncNotifying)? = nil,
        watchdog: SyncWatchdog = SyncWatchdog(),
        defaults: UserDefaults? = nil,
        now: @escaping @Sendable () -> Date = { Date() },
        isEnabled: @escaping @MainActor () -> Bool = { true }
    ) {
        self.isEnabled = isEnabled
        self.engine = engine
        self.owner = owner
        self.notifier = notifier
        self.watchdog = watchdog
        self.defaults = defaults
        self.now = now
        engine.activity.observe { [weak self] _ in
            Task { @MainActor in self?.phase = self?.engine.activity.phase }
        }
    }

    /// Whether the owner has turned syncing on for the current pairing.
    public var isOn: Bool {
        isEnabled()
    }

    /// Shows what earlier runs left behind.
    public func loadSaved() {
        let state = engine.savedState()
        lastCompleted = state?.lastCompleted
        lastSeen = engine.lastSeen()
        lastError = LastSyncError.load(defaults)
    }

    /// Starts a sync, or joins the running one and has it run once more, since there may be newer data. Returns whether
    /// the sync completed. Triggers joining one run add one more run, as wide as the widest of them asked for.
    @discardableResult
    public func sync(_ scope: SyncScope = .full) async -> Bool {
        // Nothing to do yet is not a failure.
        guard isEnabled() else {
            return true
        }
        if let running = current {
            guard running.isCancelled else {
                again = max(again ?? scope, scope)
                return await running.value
            }
            // A sync that was cancelled (a background task out of time) will not run again: a trigger that arrives
            // meanwhile waits for it to end and then starts its own, unless it was cancelled itself.
            _ = await running.value
            return Task.isCancelled ? false : await sync(scope)
        }
        let task = Task { await runUntilSettled(scope) }
        current = task
        return await task.value
    }

    /// "Sync now": ends a pause the server asked for, ends a run that gets nowhere, then syncs.
    @discardableResult
    public func syncNow() async -> Bool {
        engine.clearPause()
        if let running = current, idleTicks >= watchdog.stuckTicks {
            cancel()
            _ = await running.value
        }
        return await sync()
    }

    /// Ends the running sync at its next step, for a background task that ran out of time. Anchors already
    /// acknowledged stay saved.
    public func cancel() {
        again = nil
        current?.cancel()
    }

    /// While the app is open: a sync now and then one every `interval`.
    public func startForeground(
        every interval: Duration = .seconds(300),
        wait: @escaping @Sendable (Duration) async throws -> Void = { try await Task.sleep(for: $0) }
    ) {
        guard timer == nil else {
            return
        }
        resumeWait = wait
        timer = Task { [weak self] in
            while !Task.isCancelled {
                await self?.sync()
                do {
                    try await wait(interval)
                } catch {
                    return
                }
            }
        }
    }

    public func stopForeground() {
        timer?.cancel()
        timer = nil
        resume?.cancel()
        resume = nil
    }

    private func scheduleResume(completed: Bool) {
        resume?.cancel()
        resume = nil
        failures = completed ? 0 : failures + 1
        guard timer != nil, !completed, let delay = stop?.resumeDelay(failures: failures, now: now()) else {
            return
        }
        let wait = resumeWait
        resume = Task { [weak self] in
            guard (try? await wait(delay)) != nil, !Task.isCancelled else {
                return
            }
            await self?.sync()
        }
    }

    /// "This was me" for a for-cause rotation: device-owner authentication, then the new pin, then a sync.
    public func confirmKeyChange() async {
        guard case .confirmationRequired(let change) = stop,
              await owner.authenticate(reason: "Confirm that you replaced your server's keys.")
        else {
            return
        }
        do {
            try await engine.confirm(change)
        } catch {
            stop = error as? SyncStop ?? .tryLater
            return
        }
        stop = nil
        await sync()
    }

    private func runUntilSettled(_ scope: SyncScope) async -> Bool {
        isSyncing = true
        settledReport = SyncReport()
        var completed = false
        var scope = scope
        defer {
            isSyncing = false
            current = nil
            scheduleResume(completed: completed)
        }
        while true {
            again = nil
            completed = await runOnce(scope)
            guard let more = again, !Task.isCancelled else {
                break
            }
            scope = more
        }
        return completed
    }

    private func runOnce(_ scope: SyncScope) async -> Bool {
        do {
            let done = try await watchedRun(scope)
            report = done
            settledReport.uploaded += done.uploaded
            settledReport.deleted += done.deleted
            stop = nil
            LastSyncError.forget(defaults)
            loadSaved()
            lastError = nil
            return true
        } catch {
            let reason = Self.reason(for: error)
            let isNew = reason != stop
            stop = reason
            loadSaved()
            if reason.isFailure {
                lastError = LastSyncError(text: reason.explanation, date: now())
                lastError?.save(defaults)
            }
            if isNew, reason.concernsKeys {
                await Deadline.atMost(SyncEngine.notifyLimit) { [notifier] in
                    await notifier?.syncStopped(reason.explanation)
                }
            }
            return false
        }
    }

    /// One run of the engine. It ends when the engine does, when the watchdog sees no progress, or shortly after a
    /// cancellation, even if the engine never returns. A run given up on can no longer save (`RunLease`).
    private func watchedRun(_ scope: SyncScope) async throws -> SyncReport {
        let reply = OneReply<SyncReport>()
        let (engine, watchdog) = (engine, watchdog)
        idleTicks = 0
        let work = Task {
            do {
                reply.finish(.success(try await engine.run(scope)))
            } catch {
                reply.finish(.failure(error))
            }
        }
        let watch = Task {
            let stalled = await watchdog.stalls(engine.activity) { ticks in
                await self.note(idleTicks: ticks)
            }
            if stalled {
                reply.finish(.failure(SyncStop.stalled(engine.activity.phase)))
                work.cancel()
            }
        }
        defer {
            watch.cancel()
            note(idleTicks: 0)
        }
        return try await withTaskCancellationHandler {
            try await reply.value()
        } onCancel: {
            work.cancel()
            Task {
                try? await watchdog.wait(watchdog.grace)
                reply.finish(.failure(CancellationError()))
            }
        }
    }

    private func note(idleTicks ticks: Int) {
        idleTicks = ticks
        isStuck = ticks >= watchdog.stuckTicks
    }

    private static func reason(for error: any Error) -> SyncStop {
        error is CancellationError ? .interrupted : error as? SyncStop ?? .tryLater
    }
}
