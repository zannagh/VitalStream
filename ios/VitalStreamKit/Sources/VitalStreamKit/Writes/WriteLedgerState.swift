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
    /// Under phone keys, `"<credential>/<client idempotency key>"` of every signed write taken, until it could no longer be
    /// applied (its signing time plus the longest life of a write).
    var clientWrites: [String: Int64] = [:]

    init() {}

    init(from decoder: Decoder) throws {
        let values = try decoder.container(keyedBy: CodingKeys.self)
        entries = try values.decode([UUID: Entry].self, forKey: .entries)
        confirmed = try values.decode(Set<String>.self, forKey: .confirmed)
        applied = try values.decode([UUID].self, forKey: .applied)
        autoApplied = try values.decode([UUID: [Int64]].self, forKey: .autoApplied)
        // A ledger written before signed writes has none.
        clientWrites = try values.decodeIfPresent([String: Int64].self, forKey: .clientWrites) ?? [:]
    }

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
        clientWrites = clientWrites.filter { $0.value > nowMs }
        let dayAgo = nowMs - 86_400_000
        autoApplied = autoApplied.compactMapValues { times in
            let recent = times.filter { $0 >= dayAgo }
            return recent.isEmpty ? nil : recent
        }
    }
}
