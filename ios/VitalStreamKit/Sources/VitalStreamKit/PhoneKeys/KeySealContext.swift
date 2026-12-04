import CryptoKit
import Foundation

/// The one slot a key seal opens in. It fixes the length of the sealing secret and which public key the content must
/// have, so neither can be passed in separately.
struct KeySealContext {
    static let identityTarget = "identity"

    private enum Content {
        case identityKey(Data)
        case groupKey(Data)
        /// A root key has no public key: the identity key it opens proves it.
        case rootKey
    }

    let encoded: Data
    /// The length of the sealing secret: a root key or a recovery code.
    let secretSize: Int
    private let content: Content

    /// A private key under the root key; target is `identity` (group epoch 0) or a group name.
    static func key(userId: UUID, keyEpoch: Int64, target: String, groupEpoch: Int64, publicKey: Data) throws -> KeySealContext {
        let valid = target == identityTarget ? groupEpoch == 0 : VS1TypeGroups.groups.contains(target) && groupEpoch >= 1
        guard valid, keyEpoch >= 1, publicKey.count == 32 else {
            throw VS1Error.invalidField
        }
        let encoded = try CanonWriter.encode { writer in
            try writer.add(VS1.name)
            try writer.add(VS1.keySealLabel)
            try writer.add(PhoneManifest.version)
            try writer.add(userId)
            try writer.add(keyEpoch)
            try writer.addASCII(target)
            try writer.add(groupEpoch)
            try writer.add(publicKey)
        }
        return KeySealContext(encoded: encoded, secretSize: 32,
                              content: target == identityTarget ? .identityKey(publicKey) : .groupKey(publicKey))
    }

    /// The root key under the recovery code.
    static func recovery(userId: UUID, recoveryId: UUID, keyEpoch: Int64, identityKey: Data) throws -> KeySealContext {
        guard keyEpoch >= 1, identityKey.count == 32 else {
            throw VS1Error.invalidField
        }
        let encoded = try CanonWriter.encode { writer in
            try writer.add(VS1.name)
            try writer.add(VS1.recoverySealLabel)
            try writer.add(PhoneManifest.version)
            try writer.add(userId)
            try writer.add(recoveryId)
            try writer.add(keyEpoch)
            try writer.add(identityKey)
        }
        return KeySealContext(encoded: encoded, secretSize: RecoveryCode.size, content: .rootKey)
    }

    /// Whether the content belongs here: for a key slot, whether it is the private half of the slot's public key.
    func fits(_ raw: Data) -> Bool {
        guard raw.count == 32 else {
            return false
        }
        switch content {
        case .identityKey(let publicKey):
            return (try? Curve25519.Signing.PrivateKey(rawRepresentation: raw))?.publicKey.rawRepresentation == publicKey
        case .groupKey(let publicKey):
            return (try? Curve25519.KeyAgreement.PrivateKey(rawRepresentation: raw))?.publicKey.rawRepresentation == publicKey
        case .rootKey:
            return true
        }
    }
}
