import Foundation

/// One sync: verify the manifest, then read every type in rounds of one page each, the recent window first and the
/// history after it, seal each group's part and upload it, and save that group's anchors only after the server
/// acknowledged. Every type of every group gets a page in each round, so a long history of one type does not hold the
/// others back. A refusal with a long `Retry-After` pauses uploads until then; the anchors stay.
public struct SyncEngine: SyncRunning {
    public static let pageSize = 500
    /// How long uploads pause after 413 (the account's storage is full); the server asks for a day too.
    static let storageFullPause: TimeInterval = 24 * 3600

    private let store: any CredentialStore
    let source: any HealthChangeSource
    private let states: any SyncStateStore
    private let gate: ManifestGate
    let uploader: BatchUploader
    let seen = LastSeenLog()
    let progressLog = TypeProgressLog()
    let now: @Sendable () -> Date
    private let onRotation: @Sendable () async -> Void
    private let onContextAllowed: @Sendable (Bool) async -> Void
    let permission: @Sendable () async -> UploadPermission
    private let writes: (any WriteQueuePolling)?
    private let breadcrumb: CrashBreadcrumb?

    public init(
        store: any CredentialStore,
        device: any DeviceRequesting,
        source: any HealthChangeSource,
        states: any SyncStateStore,
        now: @escaping @Sendable () -> Date = { Date() },
        onRotation: @escaping @Sendable () async -> Void = {},
        onContextAllowed: @escaping @Sendable (Bool) async -> Void = { _ in },
        permission: @escaping @Sendable () async -> UploadPermission = { .everything },
        writes: (any WriteQueuePolling)? = nil,
        breadcrumb: CrashBreadcrumb? = nil,
        wait: @escaping @Sendable (Duration) async throws -> Void = { try await Task.sleep(for: $0) }
    ) {
        self.store = store
        self.source = source
        self.states = states
        self.now = now
        self.onRotation = onRotation
        self.onContextAllowed = onContextAllowed
        self.permission = permission
        self.writes = writes
        self.breadcrumb = breadcrumb
        gate = ManifestGate(store: store, device: device, now: now)
        uploader = BatchUploader(device: device, wait: wait, now: now)
    }

    static func listsContextGroups(_ manifest: KeyManifest) -> Bool {
        manifest.groupKey(for: "location") != nil && manifest.groupKey(for: "device") != nil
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

    /// Per type, what this app run sent and saw (memory only), for the diagnostics screen.
    public func progress() -> [String: TypeProgress] {
        guard let record = try? pairing() else {
            return [:]
        }
        return progressLog.values(for: record.deviceId)
    }

    /// How many series wait for Health to give all their points, for the diagnostics screen.
    public func deferredCount() -> Int {
        savedState()?.deferredSeries.count ?? 0
    }

    public func clearPause() {
        guard let record = try? pairing(), var state = try? states.load(), state.deviceId == record.deviceId,
              state.pausedUntil != nil
        else {
            return
        }
        state.pausedUntil = nil
        try? save(state, for: record)
    }

    public func confirm(_ change: KeyChange) async throws {
        try await gate.confirm(change, for: try pairing())
    }

    public func run() async throws -> SyncReport {
        let record = try pairing()
        // On a metered network with mobile data off, nothing goes out, not even the manifest request.
        guard await permission().recent else {
            throw SyncStop.mobileDataOff
        }
        // Before anything is read, sealed or sent.
        let manifest = try await step(.manifest) { try await verifiedManifest(for: record) }
        // The signed manifest lists the location and device keys only while the owner has context data on for the
        // account: the phone records and sends nothing of it otherwise.
        await onContextAllowed(Self.listsContextGroups(manifest))
        var run = SyncRun(record: record, manifest: manifest, state: try loadState(for: record))
        if let until = run.state.pausedUntil, until > now() {
            throw SyncStop.limitReached(until: until)
        }
        run.state.noteTypes(syncableTypes(manifest))
        try save(run.state, for: record)
        do {
            try await step(.deferredSeries) { try await retryDeferred(&run) }
            try await step(.recent) { try await pass(recent: true, run: &run) }
            try await step(.history) { try await pass(recent: false, run: &run) }
        } catch let stop as SyncStop {
            try pause(after: stop, run: &run)
            throw stop
        }
        run.state.pausedUntil = nil
        run.state.rescanPending = false
        run.state.lastCompleted = now()
        try save(run.state, for: record)
        // The same serialized run, after the uploads: what this sync just uploaded is what verifies earlier writes.
        await step(.writes) {
            await writes?.poll(WriteContext(
                userId: manifest.userId, deviceId: record.deviceId, queueSigningKey: manifest.queueSigningKey))
        }
        return run.report
    }

    /// Runs `body` with a note on disk that it runs, taken back when it returns or throws.
    private func step<Value>(_ phase: CrashPhase, _ body: () async throws -> Value) async rethrows -> Value {
        breadcrumb?.begin(phase)
        defer {
            breadcrumb?.end(phase)
        }
        return try await body()
    }

    func verifiedManifest(for record: PairingRecord) async throws -> KeyManifest {
        let check = try await gate.verified(for: record)
        if check.outcome == .identityRotated {
            await onRotation()
        }
        return check.manifest
    }

    private func loadState(for record: PairingRecord) throws -> SyncState {
        let saved: SyncState?
        do {
            saved = try states.load()
        } catch {
            throw SyncStop.storageUnavailable
        }
        if var state = saved, state.deviceId == record.deviceId {
            if state.needsRescan {
                state.startScan(now: now())
                try save(state, for: record)
            }
            return state
        }
        let fresh = SyncState(deviceId: record.deviceId, now: now())
        // Saved at once, so the source salt stays the same if this sync stops early.
        try save(fresh, for: record)
        return fresh
    }

    /// A refusal that asks to wait is remembered, so later triggers do not ask the server again before then.
    private func pause(after stop: SyncStop, run: inout SyncRun) throws {
        switch stop {
        case .limitReached(let until):
            run.state.pausedUntil = until
        case .storageFull:
            run.state.pausedUntil = now().addingTimeInterval(Self.storageFullPause)
        default:
            return
        }
        try save(run.state, for: run.record)
    }

    /// A pairing wiped while the sync ran must not get its state file back. The wipe removes the pairing before the
    /// file, so checking after the write catches every order. Only a pairing that is really gone or replaced removes
    /// the file: a Keychain that cannot be read for a moment stops this sync and keeps the anchors.
    func save(_ state: SyncState, for record: PairingRecord) throws {
        do {
            try states.save(state)
        } catch {
            throw SyncStop.storageUnavailable
        }
        let current: PairingRecord?
        do {
            current = try pairing()
        } catch SyncStop.notPaired {
            current = nil
        }
        if current != record {
            try? states.delete()
            throw SyncStop.notPaired
        }
    }
}
