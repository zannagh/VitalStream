import CryptoKit
import Foundation

/// Seals slot files to a P-256 key agreement key that never leaves this phone: on the phone a Secure Enclave key, so a
/// slot copied to another device or restored from a backup cannot be opened and counts as lost.
///
/// A sealed file is the ephemeral public key (65 bytes, X9.63) followed by ChaCha20-Poly1305 nonce, ciphertext and tag.
/// The key is HKDF-SHA256 of the shared secret, salted with both public keys; `context` is the associated data.
struct PhoneSlotSealer: Sendable {
    private static let info = Data("VS1 phone-slot seal".utf8)
    private static let publicKeySize = 65

    let publicKey: P256.KeyAgreement.PublicKey
    private let agree: @Sendable (P256.KeyAgreement.PublicKey) throws -> SharedSecret

    init(publicKey: P256.KeyAgreement.PublicKey, agree: @escaping @Sendable (P256.KeyAgreement.PublicKey) throws -> SharedSecret) {
        self.publicKey = publicKey
        self.agree = agree
    }

    /// A key in memory, for tests: no Keychain and no Secure Enclave.
    static func software(_ key: P256.KeyAgreement.PrivateKey) -> PhoneSlotSealer {
        PhoneSlotSealer(publicKey: key.publicKey) { try key.sharedSecretFromKeyAgreement(with: $0) }
    }

    /// The phone's Secure Enclave key, kept as its wrapped form in `keyFile`, which only this phone's Secure Enclave can
    /// use. Created when the file is missing; no Keychain item and no prompt. The slot folder holds the file too.
    static func secureEnclave(keyFile: URL) throws -> PhoneSlotSealer {
        let key: SecureEnclave.P256.KeyAgreement.PrivateKey
        if let wrapped = try? Data(contentsOf: keyFile) {
            guard let loaded = try? SecureEnclave.P256.KeyAgreement.PrivateKey(dataRepresentation: wrapped) else {
                throw PhoneManifestSigningError.slotUnreadable
            }
            key = loaded
        } else {
            key = try SecureEnclave.P256.KeyAgreement.PrivateKey()
            try key.dataRepresentation.write(to: keyFile, options: [.atomic, .withoutOverwriting])
        }
        return PhoneSlotSealer(publicKey: key.publicKey) { try key.sharedSecretFromKeyAgreement(with: $0) }
    }

    func seal(_ plain: Data, context: Data) throws -> Data {
        let ephemeral = P256.KeyAgreement.PrivateKey()
        let secret = try ephemeral.sharedSecretFromKeyAgreement(with: publicKey)
        let box = try ChaChaPoly.seal(plain, using: key(secret, ephemeral.publicKey), authenticating: context)
        return ephemeral.publicKey.x963Representation + box.combined
    }

    /// Throws `slotUnreadable` for anything this key cannot open: another key, another account's file, or changed bytes.
    func open(_ sealed: Data, context: Data) throws -> Data {
        do {
            let ephemeral = try P256.KeyAgreement.PublicKey(x963Representation: sealed.prefix(Self.publicKeySize))
            let box = try ChaChaPoly.SealedBox(combined: sealed.dropFirst(Self.publicKeySize))
            return try ChaChaPoly.open(box, using: key(try agree(ephemeral), ephemeral), authenticating: context)
        } catch {
            throw PhoneManifestSigningError.slotUnreadable
        }
    }

    private func key(_ secret: SharedSecret, _ ephemeral: P256.KeyAgreement.PublicKey) -> SymmetricKey {
        secret.hkdfDerivedSymmetricKey(
            using: SHA256.self, salt: ephemeral.x963Representation + publicKey.x963Representation, sharedInfo: Self.info,
            outputByteCount: 32)
    }
}
