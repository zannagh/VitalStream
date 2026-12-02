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
    /// `"<credential id>/<type>"` of every confirmed write.
    var confirmed: Set<String> = []
    var applied: [UUID] = []

    static func key(credential: UUID, type: String) -> String {
        "\(credential.uuidString)/\(type)"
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
    }
}
