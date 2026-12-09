import Foundation

extension SyncEngine {
    /// Reads one window of every type in rounds until every type came back empty. A round gives each group one page
    /// per open type, starting with the group whose turn it is (`SyncState.nextGroup`), and each group's pages are read
    /// just before they are sent. Types of a group without a key are skipped; their anchors stay where they are.
    func pass(recent: Bool, run: inout SyncRun) async throws {
        let contextPaused = run.state.contextPausedUntil.map { $0 > now() } ?? false
        let types = syncableTypes(run.manifest).filter { !(contextPaused && ContextEvent.isContextType($0)) }
        var open = Dictionary(grouping: types) { VS1TypeGroups.group(of: $0) ?? "" }
        let order = open.keys.sorted()
        while !open.isEmpty {
            // A re-scan sends the whole history again: each round waits for Wi-Fi or charging, unless the owner allowed
            // everything over mobile data. Recent data does not wait.
            if !recent, run.state.rescanPending, await !permission().history {
                throw SyncStop.waitingForWiFiOrPower
            }
            // A new type's history waits like a re-scan's; what it has left stays in `newTypes` for a later sync.
            if !recent, !run.state.newTypes.isEmpty, await !permission().history {
                open = open.compactMapValues { types in
                    let rest = types.filter { !run.state.newTypes.contains($0) }
                    return rest.isEmpty ? nil : rest
                }
            }
            for group in Self.rotated(order, from: run.state.nextGroup) where open[group] != nil {
                try Task.checkCancellation()
                let types = open[group] ?? []
                let pages = try await read(types, recent: recent, run: &run)
                // History found where none was expected (a first sync, a type's past) waits like a re-scan's.
                if !recent, pages.values.contains(where: { !$0.isEmpty }), await !permission().history {
                    throw SyncStop.waitingForWiFiOrPower
                }
                let next = Self.successor(of: group, in: order)
                guard try await deliver(pages, group: group, recent: recent, next: next, run: &run) else {
                    open[group] = nil
                    continue
                }
                // Only now: what Health did answer is sent, and the next sync starts with another group.
                if run.healthIsSilent {
                    throw SyncStop.healthTimedOut
                }
                let left = types.filter { pages[$0]?.isEmpty == false && !run.timedOut.contains($0) }
                open[group] = left.isEmpty ? nil : left
                if !recent, left.isEmpty {
                    noteHistoryRead(group, types: types, run: &run)
                }
            }
        }
    }

    /// The types this phone can send now: those of a group whose key the manifest holds.
    func syncableTypes(_ manifest: KeyManifest) -> [String] {
        source.types.sorted().filter { type in
            VS1TypeGroups.group(of: type).map { manifest.groupKey(for: $0) != nil } ?? false
        }
    }

    /// `groups` starting at `start`, or at the first one after it when it is gone; sorted, so the turn survives a
    /// change of the groups.
    static func rotated(_ groups: [String], from start: String?) -> [String] {
        guard let start, let index = groups.firstIndex(where: { $0 >= start }) else {
            return groups
        }
        return Array(groups[index...] + groups[..<index])
    }

    static func successor(of group: String, in groups: [String]) -> String? {
        guard let index = groups.firstIndex(of: group) else {
            return nil
        }
        return groups[(index + 1) % groups.count]
    }

    /// A page per type. A type Health does not answer for is left out of the rest of this sync: without a page its
    /// anchor stays where it is. The other types go on, until Health answers for too many of them.
    private func read(_ types: [String], recent: Bool, run: inout SyncRun) async throws -> [String: HealthChanges] {
        var pages: [String: HealthChanges] = [:]
        let state = run.state
        for type in types where !run.timedOut.contains(type) {
            if run.healthIsSilent {
                break
            }
            SyncProgress.report()
            do {
                let page = try await recording([type], device: run.record.deviceId, lease: run.lease) {
                    try await source.changes(
                        of: type, in: state.window(recent: recent),
                        after: state.anchor(of: type, recent: recent), limit: Self.pageSize)
                }
                pages[type] = page
                if page.timedOut {
                    run.timedOut.insert(type)
                }
            } catch SyncStop.healthTimedOut {
                run.timedOut.insert(type)
            }
        }
        return pages
    }

    /// Sends one group's part and notes a failure against its types. False when the server refused it because the owner
    /// has context data off there: only that group waits, nothing else does.
    private func deliver(
        _ pages: [String: HealthChanges], group: String, recent: Bool, next: String?, run: inout SyncRun
    ) async throws -> Bool {
        // A "Sync now" while this group is on its way ends the pause its refusal would set.
        let clears = lease.pauseClears
        do {
            try await recording(pages.keys.sorted(), device: run.record.deviceId, lease: run.lease) {
                try await send(pages, group: group, recent: recent, next: next, run: &run)
            }
            return true
        } catch SyncStop.contextOff {
            run.leftOut.insert(group)
            run.state.contextPausedUntil = now().addingTimeInterval(SyncState.contextPause)
            run.pauseClears = clears
            try save(run)
            return false
        }
    }

    /// Uploads one group's part of a round, then saves its anchors and whose turn is next.
    private func send(
        _ pages: [String: HealthChanges], group: String, recent: Bool, next: String?, run: inout SyncRun
    ) async throws {
        let types = pages.keys.sorted()
        let added = types.flatMap { pages[$0]?.added ?? [] }
        try await upload(added, group: group, history: !recent, run: &run)
        let deleted = types.flatMap { pages[$0]?.deleted ?? [] }
        if !deleted.isEmpty {
            try await requirePermission(history: !recent)
            let current = run
            try await uploader.delete(deleted) {
                try await requirePermission(history: !recent)
                try requireSamePairing(current)
                return true
            }
            run.report.deleted += deleted.count
        }
        try commit(pages, group: group, recent: recent, to: &run)
        run.state.nextGroup = next
        try save(run)
    }

    /// Notes a failure against the types it concerns, for the diagnostics screen, and passes it on.
    private func recording<Value>(
        _ types: [String], device: UUID, lease token: UUID, _ body: () async throws -> Value
    ) async throws -> Value {
        do {
            return try await body()
        } catch {
            lease.ifHolding(token) { progressLog.failed(types, error: error, for: device) }
            throw error
        }
    }

    /// Only called once everything in `pages` is acknowledged.
    private func commit(_ pages: [String: HealthChanges], group: String, recent: Bool, to run: inout SyncRun) throws {
        // Under a history re-sync: what Health gave per type from other sources, and how far back. This app's own samples
        // do not count: Health gives them back even when reading is not allowed.
        if run.state.historyResyncEpoch == run.manifest.keyEpoch, run.state.resync[group] != nil {
            for (type, page) in pages {
                let others = page.added.filter { $0.payload.sourceBundleId != ownBundleId }
                run.state.resync[group]?.read[type, default: 0] += others.count
                if let oldest = others.map(\.startMicros).min() {
                    let before = run.state.resync[group]?.oldestRead[type] ?? .max
                    run.state.resync[group]?.oldestRead[type] = min(oldest, before)
                }
            }
        }
        for (type, page) in pages {
            run.state.setAnchor(page.anchor, of: type, recent: recent)
            if !recent, page.isEmpty {
                run.state.historyRead(of: type)
            }
            run.state.deferSeries(page.deferred, of: type, now: now())
        }
        let received = pages.filter { !$0.value.added.isEmpty }.map(\.key)
        try lease.holding(run.lease) {
            seen.record(received, at: now(), for: run.record.deviceId)
            progressLog.acknowledged(pages, recent: recent, for: run.record.deviceId)
        }
    }

    /// Under a history re-sync, a group's history read to its end counts only when this run left none of it out: no type
    /// timed out and the server refused none of it. Series still to be read again are checked when offering.
    private func noteHistoryRead(_ group: String, types: [String], run: inout SyncRun) {
        guard run.state.historyResyncEpoch == run.manifest.keyEpoch, run.state.resync[group] != nil,
              !run.leftOut.contains(group), !types.contains(where: run.timedOut.contains)
        else {
            return
        }
        run.state.resync[group]?.historyRead = true
    }
}
