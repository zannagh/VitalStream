import Foundation

/// The signed fields of a write-queue item. The caller fills `userId` and `deviceId` from its own pairing, never from
/// the item, and computes `payloadHash` from the bytes it received (`WriteItemSignature.payloadHash`).
public struct WriteItem: Equatable, Sendable {
    public static let operations: Set<String> = ["create", "delete"]
    public static let tiers: Set<String> = ["standard", "restricted"]
    public static let confirmations: Set<String> = ["auto", "first_use", "every"]

    public let writeId: UUID
    public let userId: UUID
    public let deviceId: UUID
    public let credentialId: UUID
    public let operation: String
    public let type: String
    public let tier: String
    public let confirmation: String
    public let payloadHash: Data
    public let expiresAtMs: Int64

    public init(
        writeId: UUID,
        userId: UUID,
        deviceId: UUID,
        credentialId: UUID,
        operation: String,
        type: String,
        tier: String,
        confirmation: String,
        payloadHash: Data,
        expiresAtMs: Int64
    ) {
        self.writeId = writeId
        self.userId = userId
        self.deviceId = deviceId
        self.credentialId = credentialId
        self.operation = operation
        self.type = type
        self.tier = tier
        self.confirmation = confirmation
        self.payloadHash = payloadHash
        self.expiresAtMs = expiresAtMs
    }
}
