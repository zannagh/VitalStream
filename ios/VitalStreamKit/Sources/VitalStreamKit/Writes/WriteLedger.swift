import Foundation

/// The write queue's memory: outcomes by item id (replay), which (credential, type, operation) the owner confirmed
/// (first use), the ids of applied writes (delete targets) and the daily count of unasked writes. One JSON file,
/// excluded from backups; without a URL it stays in memory (tests).
///
/// It fails closed. It is the only defence against replay, so while it is missing (it was there before), unreadable or
/// cannot be saved, `isUsable` is false and the queue applies nothing; unpairing and pairing again starts a fresh one.
public final class WriteLedger: @unchecked Sendable {
    public enum Status: Equatable, Sendable {
        case ok
        /// The file is gone although this install made one.
        case lost
        case unreadable
        case writeFailed
    }

    public struct Unusable: Error, Equatable {}

    private let url: URL?
    private let onCreated: @Sendable () -> Void
    private let lock = NSLock()
    private var state = WriteLedgerState()
    private var status = Status.ok

    /// `expectExisting`: this install saved a ledger before, so a missing file means it was lost. `onCreated` runs after
    /// a fresh ledger was saved (the caller remembers that one exists).
    public init(url: URL?, expectExisting: Bool = false, onCreated: @escaping @Sendable () -> Void = {}) {
        self.url = url
        self.onCreated = onCreated
        guard let url else {
            return
        }
        do {
            let data = try Data(contentsOf: url)
            if let loaded = try? JSONDecoder().decode(WriteLedgerState.self, from: data) {
                state = loaded
            } else {
                status = .unreadable
            }
        } catch CocoaError.fileReadNoSuchFile {
            create(expectExisting: expectExisting)
        } catch {
            status = .unreadable
        }
    }

    /// `Application Support/VitalStream/write-ledger.json`; `UserDefaults` remembers that one was made.
    public static func standard() -> WriteLedger {
        let key = "writeLedgerCreated"
        return WriteLedger(
            url: URL.applicationSupportDirectory.appending(path: "VitalStream/write-ledger.json"),
            expectExisting: UserDefaults.standard.bool(forKey: key), onCreated: { UserDefaults.standard.set(true, forKey: key) })
    }

    private func create(expectExisting: Bool) {
        if expectExisting {
            status = .lost
        } else if save(state) {
            onCreated()
        } else {
            status = .writeFailed
        }
    }

    public var isUsable: Bool {
        lock.withLock { status == .ok }
    }

    /// Why the queue stopped, for the owner; nil while the ledger works.
    public var problem: String? {
        switch lock.withLock({ status }) {
        case .ok: nil
        case .lost: "The record of applied writes is missing, so replays could not be told apart."
        case .unreadable: "The record of applied writes cannot be read."
        case .writeFailed: "The record of applied writes cannot be saved."
        }
    }

    /// What was recorded for the item, if anything.
    public func outcome(of id: UUID) -> WriteOutcome? {
        lock.withLock { state.entries[id]?.outcome }
    }

    public func record(_ outcome: WriteOutcome, of id: UUID, expiresAtMs: Int64) throws {
        try mutate { $0.record(outcome, of: id, expiresAtMs: expiresAtMs) }
    }

    /// Items whose outcome the server has not heard yet, with the outcome.
    func unreported() -> [(id: UUID, outcome: WriteOutcome)] {
        lock.withLock { state.entries.filter { !$0.value.reported }.map { ($0.key, $0.value.outcome) } }
    }

    func markReported(_ id: UUID) {
        try? mutate { $0.entries[id]?.reported = true }
    }

    public func hasConfirmed(credential: UUID, type: String, operation: String) -> Bool {
        lock.withLock {
            state.confirmed.contains(WriteLedgerState.key(credential: credential, type: type, operation: operation))
        }
    }

    public func markConfirmed(credential: UUID, type: String, operation: String) throws {
        try mutate {
            $0.confirmed.insert(WriteLedgerState.key(credential: credential, type: type, operation: operation))
        }
    }

    /// Whether a signed write with this client key was taken before (under phone keys).
    func sawClientWrite(_ key: String) -> Bool {
        lock.withLock { state.clientWrites[key] != nil }
    }

    /// Remembers a signed write's client key until `untilMs`; a ledger that cannot save refuses the write.
    func noteClientWrite(_ key: String, untilMs: Int64) throws {
        try mutate { $0.clientWrites[key] = untilMs }
    }

    /// Whether this app applied the write with that id (a delete may only remove such a sample).
    public func didApply(_ id: UUID) -> Bool {
        lock.withLock { state.applied.contains(id) }
    }

    /// How many items of the credential were applied without asking since `since`.
    public func autoApplied(credential: UUID, since: Date) -> Int {
        lock.withLock { state.autoCount(of: credential, sinceMs: Int64(since.timeIntervalSince1970 * 1000)) }
    }

    public func noteAutoApplied(credential: UUID, at date: Date) throws {
        try mutate { $0.autoApplied[credential, default: []].append(Int64(date.timeIntervalSince1970 * 1000)) }
    }

    func prune(now: Date) {
        try? mutate { $0.prune(nowMs: Int64(now.timeIntervalSince1970 * 1000)) }
    }

    /// Starts over (unpairing). This is also how a lost or unreadable ledger is replaced: the pairing goes with it.
    public func wipe() {
        lock.withLock {
            state = WriteLedgerState()
            if url == nil || save(state) {
                status = .ok
                onCreated()
            } else {
                status = .writeFailed
            }
        }
    }

    private func mutate(_ body: (inout WriteLedgerState) -> Void) throws {
        try lock.withLock {
            guard status == .ok else {
                throw Unusable()
            }
            var next = state
            body(&next)
            guard save(next) else {
                status = .writeFailed
                throw Unusable()
            }
            state = next
        }
    }

    private func save(_ state: WriteLedgerState) -> Bool {
        guard let url else {
            return true
        }
        do {
            try FileManager.default.createDirectory(at: url.deletingLastPathComponent(), withIntermediateDirectories: true)
            var options: Data.WritingOptions = [.atomic]
            #if os(iOS)
            options.insert(.completeFileProtectionUntilFirstUserAuthentication)
            #endif
            try JSONEncoder().encode(state).write(to: url, options: options)
            var file = url
            var values = URLResourceValues()
            values.isExcludedFromBackup = true
            try file.setResourceValues(values)
            return true
        } catch {
            return false
        }
    }
}
