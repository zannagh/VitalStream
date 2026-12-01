import Foundation

extension SyncEngine {
    /// Reads one window of every type in rounds, one page per type and round, until every type came back empty.
    /// Types of a group without a key are skipped; their anchors stay where they are.
    func pass(recent: Bool, run: inout SyncRun) async throws {
        let manifest = run.manifest
        var open = source.types.sorted().filter { type in
            VS1TypeGroups.group(of: type).map { manifest.groupKey(for: $0) != nil } ?? false
        }
        while !open.isEmpty {
            try Task.checkCancellation()
            var pages: [String: HealthChanges] = [:]
            for type in open {
                pages[type] = try await recording([type], device: run.record.deviceId) {
                    try await source.changes(
                        of: type, in: run.state.window(recent: recent),
                        after: run.state.anchor(of: type, recent: recent), limit: Self.pageSize)
                }
            }
            let byGroup = Dictionary(grouping: open) { VS1TypeGroups.group(of: $0) ?? "" }
            for group in byGroup.keys.sorted() {
                let groupPages = pages.filter { byGroup[group]?.contains($0.key) == true }
                try await recording(groupPages.keys.sorted(), device: run.record.deviceId) {
                    try await send(groupPages, group: group, recent: recent, run: &run)
                }
            }
            open = open.filter { pages[$0]?.isEmpty == false }
        }
    }

    /// Uploads one group's part of a round, then saves its anchors.
    private func send(_ pages: [String: HealthChanges], group: String, recent: Bool, run: inout SyncRun) async throws {
        let types = pages.keys.sorted()
        let added = types.flatMap { pages[$0]?.added ?? [] }
        try await upload(added, group: group, run: &run)
        let deleted = types.flatMap { pages[$0]?.deleted ?? [] }
        if !deleted.isEmpty {
            try requireSamePairing(run.record)
            try await uploader.delete(deleted)
            run.report.deleted += deleted.count
        }
        commit(pages, recent: recent, to: &run)
        try save(run.state, for: run.record)
    }

    /// Notes a failure against the types it concerns, for the diagnostics screen, and passes it on.
    private func recording<Value>(
        _ types: [String], device: UUID, _ body: () async throws -> Value
    ) async throws -> Value {
        do {
            return try await body()
        } catch {
            progressLog.failed(types, error: error, for: device)
            throw error
        }
    }

    /// Only called once everything in `pages` is acknowledged.
    private func commit(_ pages: [String: HealthChanges], recent: Bool, to run: inout SyncRun) {
        for (type, page) in pages {
            run.state.setAnchor(page.anchor, of: type, recent: recent)
        }
        let received = pages.filter { !$0.value.added.isEmpty }.map(\.key)
        seen.record(received, at: now(), for: run.record.deviceId)
        progressLog.acknowledged(pages, recent: recent, for: run.record.deviceId)
    }
}
