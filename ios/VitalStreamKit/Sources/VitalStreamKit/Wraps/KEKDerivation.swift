import CryptoKit
import Foundation

/// The HKDF-SHA256 key derivations of VS1 wraps. Each uses its own `info = canon("VS1", label, id)`, so outputs for
/// different purposes are independent: a credential's stored verifier cannot derive its key-encryption key.
///
/// The phone holds no wraps (it never sees the root key). These exist so the kit can be checked against every vector
/// and so a later client feature can reuse them. Argon2id is not in CryptoKit: the passphrase KEK starts from the
/// Argon2id output.
public enum KEKDerivation {
    public static let keySize = 32
    public static let minCredentialSecretSize = 32

    /// `HKDF(ikm = Argon2id output, salt = pepper, info = canon("VS1", "pw", wrap_id))`.
    public static func passphraseKEK(argon2Output: SymmetricKey, pepper: Data, wrapId: UUID) throws -> SymmetricKey {
        guard argon2Output.bitCount == keySize * 8, pepper.count == keySize else {
            throw VS1Error.invalidSecret
        }
        return HKDF<SHA256>.deriveKey(inputKeyMaterial: argon2Output, salt: pepper,
                                      info: try info(VS1.passphraseLabel, wrapId), outputByteCount: keySize)
    }

    /// `HKDF(ikm = 20-byte recovery code, salt = none, info = canon("VS1", "recovery", wrap_id))`.
    public static func recoveryKEK(code: RecoveryCode, wrapId: UUID) throws -> SymmetricKey {
        HKDF<SHA256>.deriveKey(inputKeyMaterial: code.key, info: try info(VS1.recoveryLabel, wrapId),
                               outputByteCount: keySize)
    }

    /// `HKDF(ikm = secret, salt = none, info = canon("VS1", "kek", credential_id))`.
    public static func credentialKEK(secret: SymmetricKey, credentialId: UUID) throws -> SymmetricKey {
        try fromCredential(secret, credentialId, label: VS1.credentialKeyLabel)
    }

    /// `HKDF(ikm = secret, salt = none, info = canon("VS1", "verify", credential_id))`, what the server stores.
    public static func credentialVerifier(secret: SymmetricKey, credentialId: UUID) throws -> SymmetricKey {
        try fromCredential(secret, credentialId, label: VS1.credentialVerifierLabel)
    }

    private static func fromCredential(_ secret: SymmetricKey, _ id: UUID, label: String) throws -> SymmetricKey {
        guard secret.bitCount >= minCredentialSecretSize * 8 else {
            throw VS1Error.invalidSecret
        }
        return HKDF<SHA256>.deriveKey(inputKeyMaterial: secret, info: try info(label, id), outputByteCount: keySize)
    }

    private static func info(_ label: String, _ id: UUID) throws -> Data {
        try CanonWriter.encode { writer in
            try writer.add(VS1.name)
            try writer.add(label)
            try writer.add(id)
        }
    }
}
