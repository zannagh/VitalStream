import CryptoKit
import Foundation

/// Creates data keys sealed to a group key (the phone's upload path) and opens them (tests and parity with the
/// server). HPKE `info = canon("VS1", "dek", user_id, group, group_epoch)`, empty AAD, plaintext = the 32-byte key.
public enum DataKeySealer {
    /// A fresh random data key for one upload batch of `context.group`, sealed to that group's public key.
    public static func create(
        groupKey: Curve25519.KeyAgreement.PublicKey,
        context: DataKeyContext
    ) throws -> (dataKey: DataKey, sealed: SealedDataKey) {
        guard PublicKeyRules.isAcceptableX25519(groupKey.rawRepresentation) else {
            throw VS1Error.unacceptableKey
        }
        let key = SymmetricKey(size: .bits256)
        let dataKey = try DataKey(key: key, context: context)
        let info = try context.hpkeInfo()
        // Sealed straight from the key's bytes, without a copy of the key in a `Data`.
        let sealed = try key.withUnsafeBytes { try VS1HPKE.seal($0, to: groupKey, info: info) }
        let result = SealedDataKey(
            encapsulatedKey: sealed.encapsulatedKey,
            wrappedKey: sealed.ciphertext,
            commitTag: dataKey.commitTag
        )
        return (dataKey, result)
    }

    /// Opens a sealed data key and checks its commitment tag before returning it.
    public static func open(
        _ sealed: SealedDataKey,
        groupKey: Curve25519.KeyAgreement.PrivateKey,
        context: DataKeyContext
    ) throws -> DataKey {
        guard sealed.wrappedKey.count == DataKey.size + VS1HPKE.tagSize,
              sealed.commitTag.count == KeyCommitment.tagSize
        else {
            throw VS1Error.authenticationFailed
        }
        let box = HPKESealed(encapsulatedKey: sealed.encapsulatedKey, ciphertext: sealed.wrappedKey)
        var plaintext = try VS1HPKE.open(box, with: groupKey, info: try context.hpkeInfo())
        defer {
            plaintext.wipe()
        }
        let key = SymmetricKey(data: plaintext)
        guard try KeyCommitment.verify(sealed.commitTag, for: key) else {
            throw VS1Error.commitmentMismatch
        }
        return try DataKey(key: key, context: context)
    }
}
