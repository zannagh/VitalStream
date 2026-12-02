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
    /// Why the last failed sync failed; nil once one completed.
    public private(set) var lastError: LastSyncError?
    /// Why the last sync stopped; nil after a complete one.
    public private(set) var stop: SyncStop?
    public private(set) var report: SyncReport?
    public private(set) var lastCompleted: Date?
    /// When each type last sent something.
    public private(set) var lastSeen: [String: Date] = [:]

    @ObservationIgnored private let engine: any SyncRunning
    @ObservationIgnored private let owner: any OwnerAuthenticating
    @ObservationIgnored private let notifier: (any SyncNotifying)?
    @ObservationIgnored private let isEnabled: @MainActor () -> Bool
    @ObservationIgnored private var current: Task<Bool, Never>?
    @ObservationIgnored private var again = false
    /// Watchdog ticks since the running sync last got anywhere.
    @ObservationIgnored private(set) var idleTicks = 0
    @ObservationIgnored private let watchdog: SyncWatchdog
    @ObservationIgnored private let defaults: UserDefaults?
    @ObservationIgnored private let now: @Sendable () -> Date
    @ObservationIgnored private var timer: Task<Void, Never>?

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

    /// Shows what earlier runs left behind.
    public func loadSaved() {
        let state = engine.savedState()
        lastCompleted = state?.lastCompleted
        lastSeen = engine.lastSeen()
        lastError = LastSyncError.load(defaults)
    }

    /// Starts a sync, or joins the running one and has it run once more, since there may be newer data. Returns whether
    /// the sync completed.
    @discardableResult
    public func sync() async -> Bool {
        // Nothing to do yet is not a failure.
        guard isEnabled() else {
            return true
        }
        if let running = current {
            guard running.isCancelled else {
                again = true
                return await running.value
            }
            // It is ending without its work done (an expired background task): what asked now gets a run of its own.
            _ = await running.value
            return Task.isCancelled ? false : await sync()
        }
        let task = Task { await runUntilSettled() }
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
        again = false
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

    private func runUntilSettled() async -> Bool {
        isSyncing = true
        defer {
            isSyncing = false
            current = nil
        }
        var completed: Bool
        repeat {
            again = false
            completed = await runOnce()
        } while again && completed && !Task.isCancelled
        return completed
    }

    private func runOnce() async -> Bool {
        do {
            report = try await watchedRun()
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
    private func watchedRun() async throws -> SyncReport {
        let reply = OneReply<SyncReport>()
        let (engine, watchdog) = (engine, watchdog)
        idleTicks = 0
        let work = Task {
            do {
                reply.finish(.success(try await engine.run()))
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
            idleTicks = 0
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
    }

    private static func reason(for error: any Error) -> SyncStop {
        error is CancellationError ? .interrupted : error as? SyncStop ?? .tryLater
    }
}
