import Foundation

/// One sync: verify the manifest, then, group by group, read a page of every type, seal and upload it, and save the
/// anchors only after the server acknowledged. History comes in such chunks until nothing is left.
public struct SyncEngine: SyncRunning {
    public static let pageSize = 500

    private let store: any CredentialStore
    private let source: any HealthChangeSource
    private let states: any SyncStateStore
    private let gate: ManifestGate
    let uploader: BatchUploader
    private let seen = LastSeenLog()
    private let now: @Sendable () -> Date
    private let onRotation: @Sendable () async -> Void

    public init(
        store: any CredentialStore,
        device: any DeviceRequesting,
        source: any HealthChangeSource,
        states: any SyncStateStore,
        now: @escaping @Sendable () -> Date = { Date() },
        onRotation: @escaping @Sendable () async -> Void = {},
        wait: @escaping @Sendable (Duration) async throws -> Void = { try await Task.sleep(for: $0) }
    ) {
        self.store = store
        self.source = source
        self.states = states
        self.now = now
        self.onRotation = onRotation
        gate = ManifestGate(store: store, device: device, now: now)
        uploader = BatchUploader(device: device, wait: wait)
    }

    /// The stored pairing.
    public func pairing() throws -> PairingRecord {
        do {
            guard let data = try store.read(.pairing) else {
                throw SyncStop.notPaired
            }
            return try JSONDecoder().decode(PairingRecord.self, from: data)
        } catch let stop as SyncStop {
            throw stop
        } catch {
            throw SyncStop.storageUnavailable
        }
    }

    /// The state of this pairing, or nil before its first sync.
    public func savedState() -> SyncState? {
        guard let record = try? pairing(), let state = try? states.load(), state.deviceId == record.deviceId else {
            return nil
        }
        return state
    }

    public func lastSeen() -> [String: Date] {
        guard let record = try? pairing() else {
            return [:]
        }
        return seen.values(for: record.deviceId)
    }

    public func confirm(_ change: KeyChange) async throws {
        try await gate.confirm(change, for: try pairing())
    }

    public func run() async throws -> SyncReport {
        let record = try pairing()
        // Before anything is read, sealed or sent.
        let manifest = try await verifiedManifest(for: record)
        var run = SyncRun(record: record, manifest: manifest, state: try loadState(for: record))
        let byGroup = Dictionary(grouping: source.types) { VS1TypeGroups.group(of: $0) ?? "" }
        for group in byGroup.keys.sorted() where !group.isEmpty {
            try await sync(group: group, types: (byGroup[group] ?? []).sorted(), run: &run)
        }
        run.state.lastCompleted = now()
        try save(run.state, for: record)
        return run.report
    }

    func verifiedManifest(for record: PairingRecord) async throws -> KeyManifest {
        let check = try await gate.verified(for: record)
        if check.outcome == .identityRotated {
            await onRotation()
        }
        return check.manifest
    }

    private func sync(group: String, types: [String], run: inout SyncRun) async throws {
        // Without a key for the group nothing can be sealed; its anchors stay where they are.
        var open = run.manifest.groupKey(for: group) == nil ? [] : types
        while !open.isEmpty {
            try Task.checkCancellation()
            var pages: [String: HealthChanges] = [:]
            for type in open {
                pages[type] = try await source.changes(of: type, after: run.state.anchors[type], limit: Self.pageSize)
            }
            let added = open.flatMap { pages[$0]?.added ?? [] }
            try await upload(added, group: group, run: &run)
            let deleted = open.flatMap { pages[$0]?.deleted ?? [] }
            if !deleted.isEmpty {
                try requireSamePairing(run.record)
                try await uploader.delete(deleted)
                run.report.deleted += deleted.count
            }
            commit(pages, to: &run)
            try save(run.state, for: run.record)
            open = open.filter { pages[$0]?.isEmpty == false }
        }
    }

    /// Only called once everything in `pages` is acknowledged.
    private func commit(_ pages: [String: HealthChanges], to run: inout SyncRun) {
        for (type, page) in pages {
            run.state.anchors[type] = page.anchor ?? run.state.anchors[type]
        }
        let received = pages.filter { !$0.value.added.isEmpty }.map(\.key)
        seen.record(received, at: now(), for: run.record.deviceId)
    }

    private func loadState(for record: PairingRecord) throws -> SyncState {
        do {
            if let state = try states.load(), state.deviceId == record.deviceId {
                return state
            }
        } catch {
            throw SyncStop.storageUnavailable
        }
        let fresh = SyncState(deviceId: record.deviceId)
        // Saved at once, so the source salt stays the same if this sync stops early.
        try save(fresh, for: record)
        return fresh
    }

    /// A pairing wiped while the sync ran must not get its state file back. The wipe removes the pairing before the
    /// file, so checking after the write catches every order.
    private func save(_ state: SyncState, for record: PairingRecord) throws {
        do {
            try states.save(state)
        } catch {
            throw SyncStop.storageUnavailable
        }
        if (try? pairing()) != record {
            try? states.delete()
            throw SyncStop.notPaired
        }
    }
}
