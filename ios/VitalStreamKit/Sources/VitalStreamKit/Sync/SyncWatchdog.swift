import Foundation

/// Ends a sync that gets nowhere. It counts its own ticks instead of the time of day: while iOS suspends the app there
/// are none, so being suspended does not look like being stuck.
public struct SyncWatchdog: Sendable {
    let tick: Duration
    /// Ticks without progress after which the run is ended. Longer than the longest single step can take.
    let stalledTicks: Int
    /// Ticks without progress after which "Sync now" starts over instead of joining the run: 150 seconds, more than a
    /// Health query (60 seconds) or a request without any data going out (130 seconds) takes.
    let stuckTicks: Int
    /// How long a cancelled run may take to end by itself.
    let grace: Duration
    let wait: Deadline.Wait

    public init(
        tick: Duration = .seconds(15), stalledTicks: Int = 40, stuckTicks: Int = 10, grace: Duration = .seconds(2),
        wait: @escaping Deadline.Wait = { try await Task.sleep(for: $0) }
    ) {
        self.tick = tick
        self.stalledTicks = stalledTicks
        self.stuckTicks = stuckTicks
        self.grace = grace
        self.wait = wait
    }

    /// Returns true when the run stalled, false when this watch was cancelled first. `onTick` gets the number of ticks
    /// without progress.
    func stalls(_ activity: SyncActivity, onTick: @Sendable (Int) async -> Void) async -> Bool {
        var seen = activity.progress
        var idle = 0
        while idle < stalledTicks {
            guard (try? await wait(tick)) != nil, !Task.isCancelled else {
                return false
            }
            let now = activity.progress
            idle = now == seen ? idle + 1 : 0
            seen = now
            await onTick(idle)
        }
        return true
    }
}
