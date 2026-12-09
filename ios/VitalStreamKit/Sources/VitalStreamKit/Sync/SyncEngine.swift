import Foundation

/// One sync: verify the manifest, then read every type in rounds of one page each, the recent window first and the
/// history after it, seal each group's part and upload it, and save that group's anchors only after the server
/// acknowledged. Every type of every group gets a page in each round, so a long history of one type does not hold the
/// others back. A refusal with a long `Retry-After` pauses uploads until then; the anchors stay.
public struct SyncEngine: SyncRunning {
    public static let pageSize = 500
    /// How long uploads pause after 413 (the account's storage is full); the server asks for a day too.
    static let storageFullPause: TimeInterval = 24 * 3600
    /// How long one look at the write queue, and one notification, may take.
    static let writesLimit: Duration = .seconds(120)
    static let notifyLimit: Duration = .seconds(10)

    private let store: any CredentialStore
    let source: any HealthChangeSource
    private let states: any SyncStateStore
    private let gate: ManifestGate
    let uploader: BatchUploader
    public let activity = SyncActivity()
    let lease = RunLease()
    let seen = LastSeenLog()
    let progressLog = TypeProgressLog()
    let now: @Sendable () -> Date
    private let onRotation: @Sendable () async -> Void
    let onContextAllowed: @Sendable (ContextSwitchReport) async -> Void
    let contextWait: Deadline.Wait
    let permission: @Sendable () async -> UploadPermission
    private let writes: (any WriteQueuePolling)?
    private let phoneKeys: PhoneSyncKeySource?
    private let device: any DeviceRequesting
    private let breadcrumb: CrashBreadcrumb?
    /// Reads Health for the hourly summaries; nil (no summaries) unless the account's phone holds the keys.
    let summaries: (any QuantityDayReading)?

    public init(
        store: any CredentialStore,
        device: any DeviceRequesting,
        source: any HealthChangeSource,
        states: any SyncStateStore,
        now: @escaping @Sendable () -> Date = { Date() },
        onRotation: @escaping @Sendable () async -> Void = {},
        onContextAllowed: @escaping @Sendable (ContextSwitchReport) async -> Void = { _ in },
        contextWait: @escaping Deadline.Wait = { try await Task.sleep(for: $0) },
        permission: @escaping @Sendable () async -> UploadPermission = { .everything },
        writes: (any WriteQueuePolling)? = nil,
        breadcrumb: CrashBreadcrumb? = nil,
        summaries: (any QuantityDayReading)? = nil,
        phoneKeys: PhoneSyncKeySource? = nil,
        wait: @escaping @Sendable (Duration) async throws -> Void = { try await Task.sleep(for: $0) }
    ) {
        self.phoneKeys = phoneKeys
        self.device = device
        self.store = store
        self.source = source
        self.states = states
        self.now = now
        self.onRotation = onRotation
        self.onContextAllowed = onContextAllowed
        self.contextWait = contextWait
        self.permission = permission
        self.writes = writes
        self.breadcrumb = breadcrumb
        self.summaries = summaries
        gate = ManifestGate(store: store, device: device, now: now)
        uploader = BatchUploader(device: device, wait: wait, now: now)
    }

    /// The key epoch whose history this phone has sent again in full, or nil (`SyncState.historyResent`).
    public func historyResentEpoch() -> Int64? {
        (try? states.load()).flatMap { $0 }?.historyResent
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

    /// Also while a sync runs: what that run saves from now on no longer holds the context pause it had read.
    public func clearPause() {
        // A run may be saving: its anchors must not be replaced by older ones.
        lease.clearingPauses {
            guard let record = try? pairing(), var state = try? states.load(), state.deviceId == record.deviceId,
                  state.pausedUntil != nil || state.contextPausedUntil != nil
            else {
                return
            }
            state.pausedUntil = nil
            state.contextPausedUntil = nil
            try? persist(state, for: record)
        }
    }

    public func confirm(_ change: KeyChange) async throws {
        try await gate.confirm(change, for: try pairing())
    }

    public func run() async throws -> SyncReport {
        let token = lease.begin()
        lease.ifHolding(token) { breadcrumb?.endRuns() }
        defer {
            lease.ifHolding(token) { activity.enter(nil) }
        }
        let report: @Sendable () -> Void = { [lease, activity] in
            lease.ifHolding(token) { activity.step() }
        }
        return try await SyncProgress.$report.withValue(report) { try await run(token) }
    }

    private func run(_ token: UUID) async throws -> SyncReport {
        let record = try pairing()
        // On a metered network with mobile data off, nothing goes out, not even the manifest request.
        guard await permission().recent else {
            throw SyncStop.mobileDataOff
        }
        // Before anything is read, sealed or sent.
        let keys = try await step(.manifest, token) { try await syncKeys(for: record) }
        let manifest = keys.manifest
        try await noteContextSwitch(manifest, for: record, lease: token)
        // Counted before the state is read, so a "Sync now" in between is not missed.
        let clears = lease.pauseClears
        let state = try loadState(for: record, lease: token, pauseClears: clears)
        var run = SyncRun(record: record, manifest: manifest, state: state, lease: token, pauseClears: clears)
        if let until = run.state.pausedUntil, until > now() {
            throw SyncStop.limitReached(until: until)
        }
        run.state.noteTypes(syncableTypes(manifest))
        if keys.phoneGrants != nil {
            run.state.startHistoryResync(keyEpoch: manifest.keyEpoch, now: now())
        }
        try save(run)
        do {
            try await step(.deferredSeries, token) { try await retryDeferred(&run) }
            try await step(.recent, token) { try await pass(recent: true, run: &run) }
            try await step(.history, token) { try await pass(recent: false, run: &run) }
        } catch let stop as SyncStop {
            try pause(after: stop, run: &run)
            throw stop
        }
        run.state.pausedUntil = nil
        if run.timedOut.isEmpty {
            run.state.rescanPending = false
            run.state.lastCompleted = now()
        }
        try save(run)
        // The same serialized run, after the uploads: what this sync just uploaded is what verifies earlier writes.
        try await step(.writes, token) {
            let context = WriteContext(
                userId: manifest.userId, deviceId: record.deviceId, queueSigningKey: manifest.queueSigningKey,
                phoneGrants: keys.phoneGrants)
            await Deadline.atMost(Self.writesLimit) { [writes] in await writes?.poll(context) }
        }
        // Last, and on its own: whatever goes wrong here neither fails the sync nor holds back anything before it.
        if run.timedOut.isEmpty {
            try await step(.summaries, token) { await summarizeQuietly(run: &run) }
        }
        guard run.timedOut.isEmpty else {
            throw SyncStop.healthTimedOut
        }
        return run.report
    }

    /// Runs `body` with a note on disk that it runs, taken back when it returns or throws. A run that a newer one
    /// replaced begins no step.
    private func step<Value>(
        _ phase: CrashPhase, _ token: UUID, _ body: () async throws -> Value
    ) async throws -> Value {
        try lease.holding(token) {
            breadcrumb?.begin(phase, run: token)
            activity.enter(phase)
        }
        defer {
            breadcrumb?.end(phase, run: token)
        }
        return try await body()
    }

    /// Under phone keys, this phone's own confirmed manifest (`PhoneSyncKeySource`); otherwise the server's, verified.
    func syncKeys(for record: PairingRecord) async throws -> SyncKeys {
        if let phoneKeys, let userId = try gate.pinnedUserId(for: record),
           let keys = try await phoneKeys.load(userId: userId, record: record, device: device) {
            return keys
        }
        return SyncKeys(manifest: try await verifiedManifest(for: record), phoneGrants: nil)
    }

    func verifiedManifest(for record: PairingRecord) async throws -> KeyManifest {
        let check = try await gate.verified(for: record)
        if check.outcome == .identityRotated {
            await Deadline.atMost(Self.notifyLimit) { [onRotation] in await onRotation() }
        }
        return check.manifest
    }

    /// A "Sync now" since `seen` ended the pauses the copy read here may still hold: they are neither kept nor saved.
    private func loadState(for record: PairingRecord, lease token: UUID, pauseClears seen: Int) throws -> SyncState {
        let saved: SyncState?
        do {
            saved = try states.load()
        } catch {
            throw SyncStop.storageUnavailable
        }
        if var state = saved, state.deviceId == record.deviceId {
            try lease.holding(token, pausesClearedSince: seen) { cleared in
                if cleared {
                    state.pausedUntil = nil
                    state.contextPausedUntil = nil
                }
                if state.needsRescan {
                    state.startScan(now: now())
                    try persist(state, for: record)
                }
            }
            return state
        }
        let fresh = SyncState(deviceId: record.deviceId, now: now())
        // Saved at once, so the source salt stays the same if this sync stops early.
        try lease.holding(token) { try persist(fresh, for: record) }
        return fresh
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

    /// Saves unless a newer run began.
    func save(_ run: SyncRun) throws {
        try lease.holding(run.lease, pausesClearedSince: run.pauseClears) { cleared in
            var state = run.state
            if cleared {
                state.contextPausedUntil = nil
            }
            try persist(state, for: run.record)
        }
    }

    /// A pairing wiped while the sync ran must not get its state file back. The wipe removes the pairing before the
    /// file, so checking after the write catches every order. Only a pairing that is really gone or replaced removes
    /// the file: a Keychain that cannot be read for a moment stops this sync and keeps the anchors.
    private func persist(_ state: SyncState, for record: PairingRecord) throws {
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
