import Foundation

/// Schedules the background tasks and runs one through the coordinator.
@MainActor
public struct BackgroundSync {
    static let refreshDelay: TimeInterval = 15 * 60
    /// The refresh asked for while the iPhone is locked, so that one is likely to run soon after the unlock.
    static let lockedRefreshDelay: TimeInterval = 5 * 60
    /// The processing task once history is complete.
    static let idleProcessingDelay: TimeInterval = 12 * 3600

    private let coordinator: SyncCoordinator
    /// Where a task's run goes: a refresh joins the wakes' recent-only pass, and each run is logged. Without it, every
    /// task runs a full sync unlogged.
    private let wakes: SyncWakes?
    private let scheduler: any BackgroundTaskSubmitting
    private let now: @Sendable () -> Date

    public init(
        coordinator: SyncCoordinator,
        wakes: SyncWakes? = nil,
        scheduler: any BackgroundTaskSubmitting,
        now: @escaping @Sendable () -> Date = { Date() }
    ) {
        self.coordinator = coordinator
        self.wakes = wakes
        self.scheduler = scheduler
        self.now = now
    }

    public func scheduleAll() {
        BackgroundSyncKind.allCases.forEach(schedule)
    }

    /// A refused submission (as on a simulator, or with background refresh turned off) is not an error: the other
    /// triggers remain.
    public func schedule(_ kind: BackgroundSyncKind) {
        try? scheduler.submit(request(for: kind))
    }

    /// A wake found the iPhone locked: a refresh soon. iOS keeps one pending request per task, so this replaces the
    /// pending refresh instead of adding another.
    public func scheduleRefreshSoon() {
        try? scheduler.submit(
            BackgroundSyncRequest(
                kind: .refresh,
                earliest: now().addingTimeInterval(Self.lockedRefreshDelay),
                requiresNetwork: true,
                requiresPower: false))
    }

    /// Schedules the next run first, so an expired or failed one does not end the chain. Returns what to report to
    /// the system. The caller forwards the task's expiry to `expire()`.
    public func run(_ kind: BackgroundSyncKind) async -> Bool {
        schedule(kind)
        guard let wakes else {
            return await coordinator.sync()
        }
        return await wakes.wake(kind == .refresh ? .refresh : .processing).completed
    }

    /// Unpairing: no run is left scheduled, and one that is running ends.
    public func cancelAll() {
        scheduler.cancelAll()
        coordinator.cancel()
    }

    public func expire() {
        coordinator.cancel()
    }

    func request(for kind: BackgroundSyncKind) -> BackgroundSyncRequest {
        let backfilling = coordinator.lastCompleted == nil
        let delay = kind == .refresh || backfilling ? Self.refreshDelay : Self.idleProcessingDelay
        return BackgroundSyncRequest(
            kind: kind,
            earliest: now().addingTimeInterval(delay),
            requiresNetwork: true,
            requiresPower: false)
    }
}
