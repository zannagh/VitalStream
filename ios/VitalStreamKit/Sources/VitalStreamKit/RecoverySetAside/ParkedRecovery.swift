import Foundation

/// Everything a recovery that is set aside needs to go on, in one file (`ParkedRecoveries`): the credentials and the raw
/// bytes of the account's slot and key file.
struct ParkedRecovery: Codable, Equatable, Sendable {
    let parkedAtMs: Int64
    /// Counts the copies of one device, as a clock may be set back: the highest is the newest.
    let generation: Int
    /// The account the slot and key file belong to; nil when neither the pairing nor a slot says.
    let accountId: UUID?
    let credentials: ParkedCredentials
    let slot: Data?
    let keys: Data?

    func record() throws -> PairingRecord {
        try JSONDecoder().decode(PairingRecord.self, from: credentials.pairing)
    }
}
