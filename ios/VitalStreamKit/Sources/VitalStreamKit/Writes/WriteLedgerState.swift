import Foundation

/// What the phone remembers about the write queue. It is the only defence against replay: the server may hand out the
/// same signed item again (a row set back to pending keeps its valid signature).
struct WriteLedgerState: Codable, Equatable {
    struct Entry: Codable, Equatable {
        var outcome: WriteOutcome
        /// Items stay in the ledger until they could no longer be applied anyway.
        var expiresAtMs: Int64
        /// Whether the server has been told.
        var reported: Bool
    }

    /// Applied write ids are kept for good: a delete may only remove a sample this app wrote.
    static let maxApplied = 20000

    var entries: [UUID: Entry] = [:]
    /// `"<credential id>/<type>/<operation>"` of every confirmed write.
    var confirmed: Set<String> = []
    var applied: [UUID] = []
    /// Per credential, when items were applied without asking (milliseconds), for the daily cap.
    var autoApplied: [UUID: [Int64]] = [:]

    static func key(credential: UUID, type: String, operation: String) -> String {
        "\(credential.uuidString)/\(type)/\(operation)"
    }

    func autoCount(of credential: UUID, sinceMs: Int64) -> Int {
        (autoApplied[credential] ?? []).filter { $0 >= sinceMs }.count
    }

    mutating func record(_ outcome: WriteOutcome, of id: UUID, expiresAtMs: Int64) {
        entries[id] = Entry(outcome: outcome, expiresAtMs: expiresAtMs, reported: false)
        if case .applied = outcome, !applied.contains(id) {
            applied.append(id)
            if applied.count > Self.maxApplied {
                applied.removeFirst(applied.count - Self.maxApplied)
            }
        }
    }

    /// Forgets rejected and old items once they have expired and the server knows.
    mutating func prune(nowMs: Int64) {
        entries = entries.filter { !($0.value.expiresAtMs <= nowMs && $0.value.reported) }
        let dayAgo = nowMs - 86_400_000
        autoApplied = autoApplied.compactMapValues { times in
            let recent = times.filter { $0 >= dayAgo }
            return recent.isEmpty ? nil : recent
        }
    }
}
