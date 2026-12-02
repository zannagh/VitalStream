import Foundation

extension SyncEngine {
    /// Series read per sync; the rest wait for the next one.
    static let deferredPerRun = 5

    /// Reads again the deferred series that are due. One that still comes up short waits longer; one that is gone from
    /// Health is dropped; a whole one is uploaded like any sample. Nothing here stops the sync for a series.
    func retryDeferred(_ run: inout SyncRun) async throws {
        let due = run.state.deferredSeries.filter { $0.retryAt <= now() }.prefix(Self.deferredPerRun)
        for entry in due {
            try Task.checkCancellation()
            guard let group = VS1TypeGroups.group(of: entry.type), run.manifest.groupKey(for: group) != nil,
                  source.types.contains(entry.type)
            else {
                continue
            }
            SyncProgress.report()
            switch try await retry(entry) {
            case .gone:
                run.state.deferredSeries.removeAll { $0.uuid == entry.uuid }
            case .incomplete:
                if let index = run.state.deferredSeries.firstIndex(where: { $0.uuid == entry.uuid }) {
                    run.state.deferredSeries[index] = entry.failedAgain(now: now())
                }
            case .records(let samples):
                // A series that starts before the recent window is history: it waits like a re-scan does.
                let windowStart = HealthSample.micros(run.state.windowStart)
                let history = samples.contains { $0.startMicros < windowStart }
                if history, await !permission().history {
                    continue
                }
                try await upload(samples, group: group, history: history, run: &run)
                run.state.deferredSeries.removeAll { $0.uuid == entry.uuid }
            }
            try save(run)
        }
    }

    /// One that Health does not answer for waits longer, as a short one does.
    private func retry(_ entry: DeferredSeries) async throws -> SeriesRetry {
        do {
            return try await source.retrySeries(of: entry.type, uuid: entry.uuid)
        } catch SyncStop.healthTimedOut {
            return .incomplete
        }
    }
}
