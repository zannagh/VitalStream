import Foundation

extension SyncEngine {
    /// `summarize`, after the writes, in a step of its own: its errors end only the summaries of this sync. A refused
    /// batch, or full storage (413), pauses summaries alone for a week, so neither is repeated every sync and no other
    /// upload waits for them; a server asking to wait (429) pauses uploads until then, as after any batch; anything
    /// else, cancellation included, waits for the next sync.
    func summarizeQuietly(run: inout SyncRun) async {
        do {
            try await summarize(run: &run)
        } catch SyncStop.batchRefused, SyncStop.storageFull {
            run.state.summariesPausedUntil = now().addingTimeInterval(SyncState.summaryPause)
            try? save(run)
        } catch let stop as SyncStop {
            try? pause(after: stop, run: &run)
        } catch {
            return
        }
    }

    /// Writes the hourly summaries that are due (`HourlySummaryDays`), after the history: for each group with a summary
    /// type and a key, each due day, one record per quantity type with samples that day. Only with a summary reader (an
    /// account whose phone holds the keys) and while history may go out. A group's next day moves on only once its
    /// records were acknowledged; Health not answering ends the summaries of this sync, and they go on the next time.
    func summarize(run: inout SyncRun) async throws {
        guard let reader = summaries, await permission().history,
              run.state.summariesPausedUntil.map({ $0 <= now() }) ?? true
        else {
            return
        }
        let quantities = syncableTypes(run.manifest).filter { $0.hasPrefix("HKQuantityTypeIdentifier") }
        let byGroup = Dictionary(grouping: quantities) { VS1TypeGroups.group(of: $0) ?? "" }
        for group in byGroup.keys.sorted() where HourlySummaryType.of(group: group) != nil {
            let types = byGroup[group] ?? []
            for day in HourlySummaryDays.due(next: run.state.summaryNext[group], nowMicros: HealthSample.micros(now())) {
                try Task.checkCancellation()
                guard let records = try await records(of: types, group: group, day: day, reader: reader, userId: run.manifest.userId) else {
                    return
                }
                try await upload(records, group: group, history: true, run: &run)
                run.state.summaryNext[group] = day + HourlySummarizer.dayMicros
                try save(run)
            }
        }
    }

    /// The day's records of `types`; nil when Health did not answer in time.
    private func records(
        of types: [String], group: String, day: Int64, reader: any QuantityDayReading, userId: UUID
    ) async throws -> [HealthSample]? {
        var records: [HealthSample] = []
        for type in types.sorted() {
            // A background task out of time ends the summaries between types, not after a whole group's day.
            try Task.checkCancellation()
            SyncProgress.report()
            let values: [QuantityValue]
            do {
                values = try await reader.values(of: type, fromMicros: day, beforeMicros: day + HourlySummarizer.dayMicros)
            } catch SyncStop.healthTimedOut {
                return nil
            }
            // One unit per record: values of the type in another unit than its first are left out.
            guard let unit = values.first?.unit else {
                continue
            }
            let hours = HourlySummarizer.hours(of: values.filter { $0.unit == unit }, dayStart: day)
            if let record = HourlySummaryRecord.make(innerType: type, group: group, unit: unit, hours: hours, dayStart: day, userId: userId) {
                records.append(record)
            }
        }
        return records
    }
}
