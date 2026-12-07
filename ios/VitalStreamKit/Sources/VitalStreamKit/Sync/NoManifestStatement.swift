import Foundation

/// The queue-signing key's statement that the server holds no manifest for an account, as the server's
/// `NoManifestStatement`: `Ed25519(qsk, canon("VS1", "no-manifest", 2, user_id, issued_at_ms, challenge))`, the challenge
/// being the 32 random bytes this phone sent with its request. Only this statement, verified against the pinned QSK, the
/// phone's own challenge and its clock, proves `NoServerManifest`; no HTTP status can, and no recorded answer either.
public enum NoManifestStatement {
    /// How far the statement's time may lie from the phone's clock, either way.
    public static let maxAge: TimeInterval = 300
    /// The length of the challenge; any other length is refused.
    public static let challengeSize = 32

    static func message(userId: UUID, issuedAtMs: Int64, challenge: Data) throws -> Data {
        try CanonWriter.encode { writer in
            try writer.add(VS1.name)
            try writer.add(VS1.noManifestLabel)
            try writer.add(PhoneManifest.version)
            try writer.add(userId)
            try writer.add(issuedAtMs)
            try writer.add(challenge)
        }
    }

    public static func isValid(
        _ signature: Data,
        queueSigningKey: Data,
        userId: UUID,
        issuedAtMs: Int64,
        challenge: Data,
        now: Date
    ) -> Bool {
        let nowMs = now.timeIntervalSince1970 * 1000
        guard challenge.count == challengeSize, abs(nowMs - Double(issuedAtMs)) <= maxAge * 1000,
              let message = try? message(userId: userId, issuedAtMs: issuedAtMs, challenge: challenge)
        else {
            return false
        }
        return Ed25519Signature.isValid(signature, of: message, publicKey: queueSigningKey)
    }
}
