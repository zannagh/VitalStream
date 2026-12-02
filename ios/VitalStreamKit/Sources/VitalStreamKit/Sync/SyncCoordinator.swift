import Foundation
import Observation

/// The one door to the sync. Every trigger (observer, background task, foreground, timer, button) goes through
/// `sync()`, so two syncs never overlap or upload the same page twice.
@MainActor
@Observable
public final class SyncCoordinator {
    public private(set) var isSyncing = false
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
    @ObservationIgnored private var timer: Task<Void, Never>?

    /// `isEnabled` says whether the owner has turned syncing on for the current pairing.
    public init(
        engine: any SyncRunning,
        owner: any OwnerAuthenticating,
        notifier: (any SyncNotifying)? = nil,
        isEnabled: @escaping @MainActor () -> Bool = { true }
    ) {
        self.isEnabled = isEnabled
        self.engine = engine
        self.owner = owner
        self.notifier = notifier
    }

    /// Shows what earlier runs left behind.
    public func loadSaved() {
        let state = engine.savedState()
        lastCompleted = state?.lastCompleted
        lastSeen = engine.lastSeen()
    }

    /// Starts a sync, or joins the running one and has it run once more, since there may be newer data. Returns whether
    /// the sync completed.
    @discardableResult
    public func sync() async -> Bool {
        // Nothing to do yet is not a failure.
        guard isEnabled() else {
            return true
        }
        if let current {
            // A sync that was cancelled (a background task out of time) will not run again: a trigger that arrives
            // meanwhile waits for it to end and then starts its own, instead of being lost with it.
            if current.isCancelled {
                _ = await current.value
                return await sync()
            }
            again = true
            return await current.value
        }
        let task = Task { await runUntilSettled() }
        current = task
        return await task.value
    }

    /// "Sync now": ends a pause the server asked for, then syncs.
    @discardableResult
    public func syncNow() async -> Bool {
        engine.clearPause()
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
        } while again && !Task.isCancelled
        return completed
    }

    private func runOnce() async -> Bool {
        do {
            report = try await engine.run()
            stop = nil
            loadSaved()
            return true
        } catch {
            let reason = error as? SyncStop ?? .tryLater
            let isNew = reason != stop
            stop = reason
            loadSaved()
            if isNew, reason.concernsKeys {
                await notifier?.syncStopped(reason.explanation)
            }
            return false
        }
    }
}
