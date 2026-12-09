import Foundation

/// A write client's own Ed25519 signature over a write it asks for, on an account whose phone holds the keys
/// (docs/phone-keys.md, vector `vs1/client-write.json`). The phone rebuilds the message from what it decrypted and checks it
/// with the signing key of the write grant it signed itself, so the server can neither make up a write nor change one.
public enum ClientWriteSignature {
    static let version: Int64 = 1
    /// How far ahead of the phone's clock a signature may be dated.
    static let aheadMs: Int64 = 300_000

    /// `canon("VS1", "client-write", 1, user, credential, key, "create", type, start, end, value bits, unit, cycle start,
    /// signed at)`; nil for a value that is not finite, which is never signed.
    static func createMessage(
        userId: UUID, credentialId: UUID, idempotencyKey: String, type: String, startUs: Int64, endUs: Int64, value: Double,
        unit: String?, cycleStart: Bool?, signedAtMs: Int64
    ) -> Data? {
        guard value.isFinite else { return nil }
        // Negative zero signs as zero.
        let bits = Int64(bitPattern: (value + 0.0).bitPattern)
        return try? CanonWriter.encode { writer in
            try head(&writer, userId: userId, credentialId: credentialId, idempotencyKey: idempotencyKey, operation: "create")
            try writer.add(type)
            try writer.add(startUs)
            try writer.add(endUs)
            try writer.add(bits)
            try writer.add(unit ?? "")
            try writer.add(cycleStart.map { $0 ? "true" : "false" } ?? "")
            try writer.add(signedAtMs)
        }
    }

    /// `canon("VS1", "client-write", 1, user, credential, key, "delete", sample, signed at)`.
    static func deleteMessage(userId: UUID, credentialId: UUID, idempotencyKey: String, sampleUuid: UUID, signedAtMs: Int64) -> Data? {
        try? CanonWriter.encode { writer in
            try head(&writer, userId: userId, credentialId: credentialId, idempotencyKey: idempotencyKey, operation: "delete")
            try writer.add(sampleUuid)
            try writer.add(signedAtMs)
        }
    }

    private static func head(_ writer: inout CanonWriter, userId: UUID, credentialId: UUID, idempotencyKey: String, operation: String) throws {
        try writer.add(VS1.name)
        try writer.add(VS1.clientWriteLabel)
        try writer.add(version)
        try writer.add(userId)
        try writer.add(credentialId)
        try writer.add(idempotencyKey)
        try writer.add(operation)
    }
}
