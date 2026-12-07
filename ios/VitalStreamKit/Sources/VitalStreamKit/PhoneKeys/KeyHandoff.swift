import CryptoKit
import Foundation

/// Opens the server's keys sealed to this phone at the move to phone keys (docs/phone-keys.md): HPKE to the phone's
/// one-time X25519 key with `KeyHandoffContext` as info. Payload: `canon(identity_seed, canon(name, group_epoch,
/// private_key, …))`, names ascending by their bytes, epochs ascending within a name. Then it checks the keys: the identity
/// key must be the one the phone pinned, and the newest key of every group exactly what the last server manifest lists,
/// with no other group. Older epochs are taken as they are; the test read checks them.
enum KeyHandoff {
    private static let keySize = 32

    static func open(
        _ sealed: HPKESealed,
        oneTimeKey: Curve25519.KeyAgreement.PrivateKey,
        context: KeyHandoffContext,
        pinnedIdentityKey: Data,
        currentGroups: [ManifestGroupKey]
    ) throws -> KeyHandoffKeys {
        guard let plain = try? VS1HPKE.open(sealed, with: oneTimeKey, info: try context.hpkeInfo()) else {
            throw KeyHandoffRefusal.unreadable
        }
        guard let keys = try? parse(plain) else {
            throw KeyHandoffRefusal.malformed
        }
        guard ConstantTime.equals(keys.identity.publicKey.rawRepresentation, pinnedIdentityKey) else {
            throw KeyHandoffRefusal.identityMismatch
        }
        try check(keys.groups, against: currentGroups)
        return keys
    }

    private static func parse(_ plain: Data) throws -> KeyHandoffKeys {
        var reader = CanonReader(plain)
        let identity = try Curve25519.Signing.PrivateKey(rawRepresentation: try reader.readField(length: keySize))
        var list = CanonReader(try reader.readField())
        try reader.ensureEnd()
        var groups: [HandoffGroupKey] = []
        while !list.isAtEnd {
            guard let name = String(data: try list.readField(), encoding: .utf8), !name.isEmpty else {
                throw VS1Error.malformedEncoding
            }
            let epoch = try list.readInt64()
            let key = try Curve25519.KeyAgreement.PrivateKey(rawRepresentation: try list.readField(length: keySize))
            guard epoch >= 1, groups.last.map({ precedes($0, name, epoch) }) ?? true else {
                throw VS1Error.malformedEncoding
            }
            groups.append(HandoffGroupKey(group: name, groupEpoch: epoch, privateKey: key))
        }
        return KeyHandoffKeys(identity: identity, groups: groups)
    }

    private static func precedes(_ last: HandoffGroupKey, _ name: String, _ epoch: Int64) -> Bool {
        last.group == name ? last.groupEpoch < epoch : last.group.utf8.lexicographicallyPrecedes(name.utf8)
    }

    private static func check(_ groups: [HandoffGroupKey], against current: [ManifestGroupKey]) throws {
        let newest = Dictionary(groups.map { ($0.group, $0) }, uniquingKeysWith: { $0.groupEpoch > $1.groupEpoch ? $0 : $1 })
        guard Set(newest.keys) == Set(current.map(\.group)) else {
            throw KeyHandoffRefusal.groupMismatch
        }
        for listed in current {
            guard let key = newest[listed.group], key.groupEpoch == listed.groupEpoch,
                  ConstantTime.equals(key.privateKey.publicKey.rawRepresentation, listed.publicKey)
            else {
                throw KeyHandoffRefusal.groupMismatch
            }
        }
    }
}
