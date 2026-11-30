import CryptoKit
import Foundation

/// The queue-signing key's statement that a manifest is the account's current one, as the server's `SyncFreshness`:
/// `Ed25519(qsk, canon("VS1", "sync-fresh", user_id, SHA-256(signed_manifest), issued_at_ms))`. It stops a database
/// writer from serving an older, validly signed manifest as current.
public enum SyncFreshness {
    /// How far the statement's time may lie from the phone's clock, either way.
    public static let maxAge: TimeInterval = 300

    static func message(userId: UUID, signedManifest: Data, issuedAtMs: Int64) throws -> Data {
        try CanonWriter.encode { writer in
            try writer.add(VS1.name)
            try writer.add(VS1.syncFreshnessLabel)
            try writer.add(userId)
            try writer.add(Data(SHA256.hash(data: signedManifest)))
            try writer.add(issuedAtMs)
        }
    }

    public static func isValid(
        _ signature: Data,
        queueSigningKey: Data,
        userId: UUID,
        signedManifest: Data,
        issuedAtMs: Int64,
        now: Date
    ) -> Bool {
        let nowMs = now.timeIntervalSince1970 * 1000
        guard abs(nowMs - Double(issuedAtMs)) <= maxAge * 1000,
              let message = try? message(userId: userId, signedManifest: signedManifest, issuedAtMs: issuedAtMs)
        else {
            return false
        }
        return Ed25519Signature.isValid(signature, of: message, publicKey: queueSigningKey)
    }
}
