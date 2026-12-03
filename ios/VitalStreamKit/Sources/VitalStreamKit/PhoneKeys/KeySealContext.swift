import Foundation

/// The associated data of a key seal, which is also its HKDF info. It names the one slot a seal opens in.
struct KeySealContext {
    static let identityTarget = "identity"

    let encoded: Data

    /// A private key under the root key; target is `identity` (group epoch 0) or a group name.
    static func key(userId: UUID, keyEpoch: Int64, target: String, groupEpoch: Int64, publicKey: Data) throws -> KeySealContext {
        let valid = target == identityTarget ? groupEpoch == 0 : VS1TypeGroups.groups.contains(target) && groupEpoch >= 1
        guard valid, keyEpoch >= 1, publicKey.count == 32 else {
            throw VS1Error.invalidField
        }
        return KeySealContext(encoded: try CanonWriter.encode { writer in
            try writer.add(VS1.name)
            try writer.add(VS1.keySealLabel)
            try writer.add(PhoneManifest.version)
            try writer.add(userId)
            try writer.add(keyEpoch)
            try writer.addASCII(target)
            try writer.add(groupEpoch)
            try writer.add(publicKey)
        })
    }

    /// The root key under the recovery code.
    static func recovery(userId: UUID, recoveryId: UUID, keyEpoch: Int64, identityKey: Data) throws -> KeySealContext {
        guard keyEpoch >= 1, identityKey.count == 32 else {
            throw VS1Error.invalidField
        }
        return KeySealContext(encoded: try CanonWriter.encode { writer in
            try writer.add(VS1.name)
            try writer.add(VS1.recoverySealLabel)
            try writer.add(PhoneManifest.version)
            try writer.add(userId)
            try writer.add(recoveryId)
            try writer.add(keyEpoch)
            try writer.add(identityKey)
        })
    }
}
