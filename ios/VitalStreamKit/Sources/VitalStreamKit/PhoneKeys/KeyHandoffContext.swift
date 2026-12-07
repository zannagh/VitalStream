import Foundation

/// What the server's key handoff is bound to: the account, the move, and the last server manifest. The phone takes all of
/// it from its own pin and the move it started, never from the server's answer.
struct KeyHandoffContext: Equatable, Sendable {
    let userId: UUID
    let moveId: UUID
    let oldCounter: Int64
    let oldManifestHash: Data

    /// `canon("VS1", "key-handoff", 2, user_id, move_id, old_counter, old_manifest_hash)`.
    func hpkeInfo() throws -> Data {
        try CanonWriter.encode { writer in
            try writer.add(VS1.name)
            try writer.add(VS1.keyHandoffLabel)
            try writer.add(PhoneManifest.version)
            try writer.add(userId)
            try writer.add(moveId)
            try writer.add(oldCounter)
            try writer.add(oldManifestHash)
        }
    }
}
