import Foundation

/// A queue item as the server hands it out (`GET /sync/v1/writes`): signed fields and the sealed payload. Nothing in it
/// is trusted until `WriteVerifier` has checked it.
public struct QueuedWrite: Equatable, Sendable, Decodable {
    public let id: UUID
    public let credentialId: UUID
    public let operation: String
    public let type: String
    public let tier: String
    public let confirmation: String
    public let expiresAtMs: Int64
    public let hpkeEnc: Data
    public let ciphertext: Data
    public let signature: Data

    public init(
        id: UUID, credentialId: UUID, operation: String, type: String, tier: String, confirmation: String,
        expiresAtMs: Int64, hpkeEnc: Data, ciphertext: Data, signature: Data
    ) {
        self.id = id
        self.credentialId = credentialId
        self.operation = operation
        self.type = type
        self.tier = tier
        self.confirmation = confirmation
        self.expiresAtMs = expiresAtMs
        self.hpkeEnc = hpkeEnc
        self.ciphertext = ciphertext
        self.signature = signature
    }
}
