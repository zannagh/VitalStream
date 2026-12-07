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

    /// The name of the key file, always in the slot folder: the next slot write flushes the folder, so after a power cut
    /// the key cannot be gone while slots sealed to it remain.
    static let keyFileName = "slot.key"

    /// The phone's Secure Enclave key, kept as its wrapped form in the slot folder (`keyFileName`). A key that cannot be
    /// used now throws `slotKeyUnavailable`. A key the Secure Enclave cannot open or decode while the phone is unlocked and
    /// its protected data is available counts towards `slotKeyLost` (`SlotKeyFailures`); a key that opens clears the count.
    static func secureEnclave(slotFolder: URL, protectedDataAvailable: Bool, now: SlotKeyMoment) throws -> PhoneSlotSealer {
        try opening(
            slotFolder: slotFolder, protectedDataAvailable: protectedDataAvailable, now: now, open: secureEnclave(keyFile:))
    }

    /// `open` with the never-opens rule around it; the Secure Enclave is passed in only so tests can stand in for it. Only
    /// `SlotKeyUnopenable` counts; every other error, such as a key file that cannot be read now, passes through.
    static func opening(
        slotFolder: URL, protectedDataAvailable: Bool, now: SlotKeyMoment, open: (URL) throws -> PhoneSlotSealer
    ) throws -> PhoneSlotSealer {
        do {
            let sealer = try open(slotFolder.appendingPathComponent(keyFileName))
            try? SlotKeyFailures.clear(slotFolder)
            return sealer
        } catch is SlotKeyUnopenable {
            guard protectedDataAvailable, try SlotKeyFailures.record(slotFolder, now: now) else {
                throw PhoneManifestSigningError.slotKeyUnavailable
            }
            throw PhoneManifestSigningError.slotKeyLost
        }
    }

    /// The Secure Enclave key whose wrapped form is in `keyFile`, which only this phone's Secure Enclave can use. Made only
    /// when the file does not exist, under the file's lock, so two processes end up with one key; no Keychain item and no
    /// prompt. A file or key that cannot be used now throws `slotKeyUnavailable`, never a new key.
    private static func secureEnclave(keyFile: URL) throws -> PhoneSlotSealer {
        let wrapped = try PhoneSlotKeyFile.loadOrCreate(keyFile) {
            try SecureEnclave.P256.KeyAgreement.PrivateKey().dataRepresentation
        }
        // A blob this Secure Enclave cannot open may be another phone's, or the Secure Enclave is not ready: the slots
        // say which when they do not open, so this is only "try again later".
        guard let key = try? SecureEnclave.P256.KeyAgreement.PrivateKey(dataRepresentation: wrapped) else {
            throw SlotKeyUnopenable()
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
    /// An error of the key agreement itself, such as a Secure Enclave not ready yet, is thrown as it is: try again later.
    func open(_ sealed: Data, context: Data) throws -> Data {
        guard let ephemeral = try? P256.KeyAgreement.PublicKey(x963Representation: sealed.prefix(Self.publicKeySize)),
              let box = try? ChaChaPoly.SealedBox(combined: sealed.dropFirst(Self.publicKeySize))
        else {
            throw PhoneManifestSigningError.slotUnreadable
        }
        let secret = try agree(ephemeral)
        guard let plain = try? ChaChaPoly.open(box, using: key(secret, ephemeral), authenticating: context) else {
            throw PhoneManifestSigningError.slotUnreadable
        }
        return plain
    }

    private func key(_ secret: SharedSecret, _ ephemeral: P256.KeyAgreement.PublicKey) -> SymmetricKey {
        secret.hkdfDerivedSymmetricKey(
            using: SHA256.self, salt: ephemeral.x963Representation + publicKey.x963Representation, sharedInfo: Self.info,
            outputByteCount: 32)
    }
}
