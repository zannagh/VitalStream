import CryptoKit
import Foundation

/// The cryptographic part of checking a write-queue item: the queue-signing key's Ed25519 signature over
/// `canon("VS1", "write-item", write_id, user_id, device_id, credential_id, op, type, tier, confirmation, payload_hash,
/// expires_at_ms)`. Expiry, replay, payload-field and tier checks are policy and come with the write queue.
public enum WriteItemSignature {
    public static let payloadHashSize = 32

    /// `SHA-256(hpke_enc || ciphertext)` of the payload sealed to this device, from the bytes as received.
    public static func payloadHash(encapsulatedKey: Data, ciphertext: Data) -> Data {
        var hash = SHA256()
        hash.update(data: encapsulatedKey)
        hash.update(data: ciphertext)
        return Data(hash.finalize())
    }

    /// The signed message. Throws for an unknown operation, tier or confirmation or a malformed hash.
    public static func message(for item: WriteItem) throws -> Data {
        guard WriteItem.operations.contains(item.operation),
              WriteItem.tiers.contains(item.tier),
              WriteItem.confirmations.contains(item.confirmation),
              item.payloadHash.count == payloadHashSize
        else {
            throw VS1Error.invalidField
        }
        return try CanonWriter.encode { writer in
            try writer.add(VS1.name)
            try writer.add(VS1.writeItemLabel)
            try writer.add(item.writeId)
            try writer.add(item.userId)
            try writer.add(item.deviceId)
            try writer.add(item.credentialId)
            try writer.addASCII(item.operation)
            try writer.addASCII(item.type)
            try writer.addASCII(item.tier)
            try writer.addASCII(item.confirmation)
            try writer.add(item.payloadHash)
            try writer.add(item.expiresAtMs)
        }
    }

    /// Whether `signature` is the pinned queue-signing key's signature over `item`. Any malformed input is false.
    public static func isValid(_ signature: Data, for item: WriteItem, queueSigningKey: Data) -> Bool {
        guard let message = try? message(for: item) else {
            return false
        }
        return Ed25519Signature.isValid(signature, of: message, publicKey: queueSigningKey)
    }
}
