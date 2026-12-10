import Foundation

extension SyncEngine {
    /// The reads and uploads of one sync. A full one retries deferred series, then reads the recent window and the
    /// history; a recent-only one reads the recent window and nothing else.
    func passes(_ scope: SyncScope, run: inout SyncRun) async throws {
        do {
            if scope == .full {
                try await step(.deferredSeries, run.lease) { try await retryDeferred(&run) }
            }
            try await step(.recent, run.lease) { try await pass(recent: true, run: &run) }
            if scope == .full {
                try await step(.history, run.lease) { try await pass(recent: false, run: &run) }
            }
        } catch let stop as SyncStop {
            try pause(after: stop, run: &run)
            throw stop
        }
    }

    /// A recent-only sync saves its anchors and ends: the history, a pending re-scan and the last completed sync stay as
    /// they were, for the next full sync.
    func finishRecentOnly(_ run: SyncRun) throws -> SyncReport {
        try save(run)
        guard run.timedOut.isEmpty else {
            throw SyncStop.healthTimedOut
        }
        return run.report
    }

    /// A refusal that asks to wait is remembered, so later triggers do not ask the server again before then.
    func pause(after stop: SyncStop, run: inout SyncRun) throws {
        switch stop {
        case .limitReached(let until):
            run.state.pausedUntil = until
        case .storageFull:
            run.state.pausedUntil = now().addingTimeInterval(Self.storageFullPause)
        default:
            return
        }
        try save(run)
    }
}
