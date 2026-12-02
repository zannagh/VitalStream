import Foundation

/// The write queue's memory: outcomes by item id (replay), which (credential, type) pairs the owner confirmed
/// (first-use), and the ids of applied writes (delete targets). One JSON file, excluded from backups; without a URL it
/// stays in memory (tests).
public final class WriteLedger: @unchecked Sendable {
    private let url: URL?
    private let lock = NSLock()
    private var state: WriteLedgerState

    public init(url: URL?) {
        self.url = url
        state = url.flatMap { try? Data(contentsOf: $0) }.flatMap { try? JSONDecoder().decode(WriteLedgerState.self, from: $0) }
            ?? WriteLedgerState()
    }

    /// `Application Support/VitalStream/write-ledger.json`.
    public static func standard() -> WriteLedger {
        WriteLedger(url: URL.applicationSupportDirectory.appending(path: "VitalStream/write-ledger.json"))
    }

    /// What was recorded for the item, if anything.
    public func outcome(of id: UUID) -> WriteOutcome? {
        locked { $0.entries[id]?.outcome }
    }

    public func record(_ outcome: WriteOutcome, of id: UUID, expiresAtMs: Int64) {
        locked {
            $0.record(outcome, of: id, expiresAtMs: expiresAtMs)
            return save($0)
        }
    }

    /// Items whose outcome the server has not heard yet, with the outcome.
    func unreported() -> [(id: UUID, outcome: WriteOutcome)] {
        locked { $0.entries.filter { !$0.value.reported }.map { ($0.key, $0.value.outcome) } }
    }

    func markReported(_ id: UUID) {
        locked {
            $0.entries[id]?.reported = true
            return save($0)
        }
    }

    public func hasConfirmed(credential: UUID, type: String) -> Bool {
        locked { $0.confirmed.contains(WriteLedgerState.key(credential: credential, type: type)) }
    }

    public func markConfirmed(credential: UUID, type: String) {
        locked {
            $0.confirmed.insert(WriteLedgerState.key(credential: credential, type: type))
            return save($0)
        }
    }

    /// Whether this app applied the write with that id (a delete may only remove such a sample).
    public func didApply(_ id: UUID) -> Bool {
        locked { $0.applied.contains(id) }
    }

    func prune(now: Date) {
        locked {
            $0.prune(nowMs: Int64(now.timeIntervalSince1970 * 1000))
            return save($0)
        }
    }

    /// Forgets everything (unpairing).
    public func wipe() {
        locked {
            $0 = WriteLedgerState()
            return save($0)
        }
    }

    @discardableResult
    private func locked<Value>(_ body: (inout WriteLedgerState) -> Value) -> Value {
        lock.lock()
        defer { lock.unlock() }
        return body(&state)
    }

    private func save(_ state: WriteLedgerState) {
        guard let url else {
            return
        }
        try? FileManager.default.createDirectory(at: url.deletingLastPathComponent(), withIntermediateDirectories: true)
        var options: Data.WritingOptions = [.atomic]
        #if os(iOS)
        options.insert(.completeFileProtectionUntilFirstUserAuthentication)
        #endif
        guard let data = try? JSONEncoder().encode(state), (try? data.write(to: url, options: options)) != nil else {
            return
        }
        var file = url
        var values = URLResourceValues()
        values.isExcludedFromBackup = true
        try? file.setResourceValues(values)
    }
}
