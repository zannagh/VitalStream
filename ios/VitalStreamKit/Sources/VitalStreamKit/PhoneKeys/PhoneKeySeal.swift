import CryptoKit
import Foundation

/// The phone's key seals: private keys under the root key, and the root key under the recovery code. The sealing secret
/// is 32 bytes (root key) or 20 bytes (recovery code). Layout: `salt(32) ‖ ciphertext(32) ‖ tag(16)`.
enum PhoneKeySeal {
    static let saltSize = 32
    static let secretSize = 32
    static let sealedSize = 80
    private static let nonce = Data(count: 12)

    /// Seals `secret` with a fresh salt. Test vectors pass their own.
    static func seal(_ secret: Data, under sealingSecret: SymmetricKey, context: KeySealContext, salt: Data? = nil) throws -> Data {
        let salt = salt ?? SymmetricKey(size: .bits256).withUnsafeBytes { Data($0) }
        guard secret.count == secretSize, salt.count == saltSize else {
            throw VS1Error.invalidSecret
        }
        let key = try derive(sealingSecret, salt: salt, context: context)
        let box = try ChaChaPoly.seal(secret, using: key, nonce: try ChaChaPoly.Nonce(data: nonce), authenticating: context.encoded)
        return salt + box.ciphertext + box.tag
    }

    /// Opens a seal; any failure is `VS1Error.authenticationFailed`.
    static func open(_ sealed: Data, under sealingSecret: SymmetricKey, context: KeySealContext) throws -> Data {
        guard sealed.count == sealedSize else {
            throw VS1Error.authenticationFailed
        }
        let key = try derive(sealingSecret, salt: Data(sealed.prefix(saltSize)), context: context)
        do {
            let box = try ChaChaPoly.SealedBox(combined: nonce + sealed.dropFirst(saltSize))
            return try ChaChaPoly.open(box, using: key, authenticating: context.encoded)
        } catch {
            throw VS1Error.authenticationFailed
        }
    }

    /// Opens the identity key and checks that it belongs to `publicKey`.
    static func openIdentityKey(_ sealed: Data, rootKey: SymmetricKey, context: KeySealContext, publicKey: Data) throws
        -> Curve25519.Signing.PrivateKey {
        var raw = try open(sealed, under: rootKey, context: context)
        defer { raw.wipe() }
        let key = try Curve25519.Signing.PrivateKey(rawRepresentation: raw)
        guard key.publicKey.rawRepresentation == publicKey else {
            throw VS1Error.authenticationFailed
        }
        return key
    }

    /// Opens a group key and checks that it belongs to `publicKey`.
    static func openGroupKey(_ sealed: Data, rootKey: SymmetricKey, context: KeySealContext, publicKey: Data) throws
        -> Curve25519.KeyAgreement.PrivateKey {
        var raw = try open(sealed, under: rootKey, context: context)
        defer { raw.wipe() }
        let key = try Curve25519.KeyAgreement.PrivateKey(rawRepresentation: raw)
        guard key.publicKey.rawRepresentation == publicKey else {
            throw VS1Error.authenticationFailed
        }
        return key
    }

    /// A fresh salt gives every seal its own key, so the fixed nonce is used once per key.
    private static func derive(_ secret: SymmetricKey, salt: Data, context: KeySealContext) throws -> SymmetricKey {
        guard secret.bitCount == secretSize * 8 || secret.bitCount == RecoveryCode.size * 8 else {
            throw VS1Error.invalidSecret
        }
        return HKDF<SHA256>.deriveKey(inputKeyMaterial: secret, salt: salt, info: context.encoded, outputByteCount: 32)
    }
}
