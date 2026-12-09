import CryptoKit
import Foundation

/// The recovery code's verifier: `HKDF-SHA256(ikm = code, salt = none, info = canon("VS1", "recovery-verify", 2,
/// user_id, recovery_id), 32)`. The phone gives it to the server, which keeps it instead of the code, so it can let one
/// recovery through a freeze. Its own label: it never equals a key that opens the recovery seal.
enum RecoveryVerifier {
    static let codeSize = 20

    static func derive(code: Data, userId: UUID, recoveryId: UUID) throws -> Data {
        guard code.count == codeSize else {
            throw VS1Error.invalidSecret
        }
        let info = try CanonWriter.encode { writer in
            try writer.add(VS1.name)
            try writer.add(VS1.recoveryVerifierLabel)
            try writer.add(PhoneManifest.version)
            try writer.add(userId)
            try writer.add(recoveryId)
        }
        let key = HKDF<SHA256>.deriveKey(inputKeyMaterial: SymmetricKey(data: code), info: info, outputByteCount: 32)
        return key.withUnsafeBytes { Data($0) }
    }

    /// The recovering phone's proof that it holds the code, bound to its change 4: `HMAC-SHA256(key = verifier,
    /// canon("VS1", "recovery-proof", 2, user_id, recovery_id, SHA-256(manifest)))`. This is all of the code that leaves
    /// the phone; the server checks it with the verifier it keeps.
    static func proof(code: Data, userId: UUID, recoveryId: UUID, manifest: Data) throws -> Data {
        let verifier = SymmetricKey(data: try derive(code: code, userId: userId, recoveryId: recoveryId))
        let message = try CanonWriter.encode { writer in
            try writer.add(VS1.name)
            try writer.add(VS1.recoveryProofLabel)
            try writer.add(PhoneManifest.version)
            try writer.add(userId)
            try writer.add(recoveryId)
            try writer.add(Data(SHA256.hash(data: manifest)))
        }
        return Data(HMAC<SHA256>.authenticationCode(for: message, using: verifier))
    }

    /// The owner's proof of the code for a move to a new phone, bound to the handoff and its change 3:
    /// `HMAC-SHA256(key = verifier, canon("VS1", "phone-change-proof", 2, user_id, recovery_id, handoff_id, SHA-256(change 3)))`.
    static func phoneChangeProof(code: Data, userId: UUID, recoveryId: UUID, handoffId: UUID, manifest: Data) throws -> Data {
        try phoneChangeProof(
            verifier: try derive(code: code, userId: userId, recoveryId: recoveryId), userId: userId, recoveryId: recoveryId,
            handoffId: handoffId, manifest: manifest)
    }

    /// As `phoneChangeProof(code:…)`, from the code's verifier: the prepared move keeps that, never the code.
    static func phoneChangeProof(verifier raw: Data, userId: UUID, recoveryId: UUID, handoffId: UUID, manifest: Data) throws -> Data {
        let verifier = SymmetricKey(data: raw)
        let message = try CanonWriter.encode { writer in
            try writer.add(VS1.name)
            try writer.add(VS1.phoneChangeProofLabel)
            try writer.add(PhoneManifest.version)
            try writer.add(userId)
            try writer.add(recoveryId)
            try writer.add(handoffId)
            try writer.add(Data(SHA256.hash(data: manifest)))
        }
        return Data(HMAC<SHA256>.authenticationCode(for: message, using: verifier))
    }
}
