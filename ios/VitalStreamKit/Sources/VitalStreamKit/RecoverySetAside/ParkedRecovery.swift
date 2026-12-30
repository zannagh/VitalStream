import Foundation

/// Everything a recovery that is set aside needs to go on, in one file (`ParkedRecoveries`): the credentials and the raw
/// bytes of the account's slot and key file. Or, without credentials, only keys that made room for a continued recovery.
struct ParkedRecovery: Codable, Equatable, Sendable {
    let parkedAtMs: Int64
    /// Counts the copies of one device, as a clock may be set back: the highest is the newest.
    let generation: Int
    /// The account the slot and key file belong to; nil when neither the pairing nor a slot says.
    let accountId: UUID?
    /// Nil for keys alone: they can be deleted, not continued.
    let credentials: ParkedCredentials?
    let slot: Data?
    let keys: Data?
    /// The server of keys alone; a recovery's pairing names its own.
    var server: ServerAddress?

    func record() throws -> PairingRecord {
        guard let credentials else {
            throw RecoverySetAsideError.keysOnly
        }
        return try JSONDecoder().decode(PairingRecord.self, from: credentials.pairing)
    }
}
