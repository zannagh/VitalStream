import Foundation

/// The queue-signing key's statement that the server holds no manifest for an account, as the server's
/// `NoManifestStatement`: `Ed25519(qsk, canon("VS1", "no-manifest", 2, user_id, issued_at_ms))`. Only this statement,
/// verified against the pinned QSK and the phone's clock, may later prove `NoServerManifest`; no HTTP status can.
public enum NoManifestStatement {
    /// How far the statement's time may lie from the phone's clock, either way.
    public static let maxAge: TimeInterval = 300

    static func message(userId: UUID, issuedAtMs: Int64) throws -> Data {
        try CanonWriter.encode { writer in
            try writer.add(VS1.name)
            try writer.add(VS1.noManifestLabel)
            try writer.add(PhoneManifest.version)
            try writer.add(userId)
            try writer.add(issuedAtMs)
        }
    }

    public static func isValid(
        _ signature: Data,
        queueSigningKey: Data,
        userId: UUID,
        issuedAtMs: Int64,
        now: Date
    ) -> Bool {
        let nowMs = now.timeIntervalSince1970 * 1000
        guard abs(nowMs - Double(issuedAtMs)) <= maxAge * 1000,
              let message = try? message(userId: userId, issuedAtMs: issuedAtMs)
        else {
            return false
        }
        return Ed25519Signature.isValid(signature, of: message, publicKey: queueSigningKey)
    }
}
