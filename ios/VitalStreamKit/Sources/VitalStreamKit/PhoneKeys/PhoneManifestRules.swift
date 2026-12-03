import Foundation

/// The structural rules of a phone-signed manifest, the same when signing and when parsing.
enum PhoneManifestRules {
    private static let hashSize = 32

    static func validate(_ manifest: PhoneManifest) throws {
        guard manifest.keyEpoch >= 1, manifest.counter >= 1, manifest.signedAtMs >= 1,
              hasValidChange(manifest),
              PublicKeyRules.isAcceptableEd25519(manifest.identityKey),
              hasValidPhone(manifest),
              hasValidGroups(manifest.groups),
              hasValidGrants(manifest.grants),
              keysAreDistinct(manifest)
        else {
            throw PhoneManifestRefusal.malformed
        }
    }

    private static func hasValidChange(_ manifest: PhoneManifest) -> Bool {
        guard manifest.previousHash.count == (manifest.change == .genesis ? 0 : hashSize) else {
            return false
        }
        if manifest.changesIdentity {
            return manifest.keyEpoch >= 2
                && PublicKeyRules.isAcceptableEd25519(manifest.previousIdentityKey)
                && manifest.previousIdentitySignature.count == Ed25519Signature.signatureSize
        }
        return manifest.previousIdentityKey.isEmpty
            && manifest.previousIdentitySignature.isEmpty
            && (manifest.change != .genesis || (manifest.keyEpoch == 1 && manifest.counter == 1))
    }

    /// Exactly one phone: a second one is not planned, so a list of two is refused until there are rules for it.
    private static func hasValidPhone(_ manifest: PhoneManifest) -> Bool {
        manifest.phones.count == 1
            && manifest.phones[0].phoneId == manifest.signingPhoneId
            && PublicKeyRules.isAcceptableX25519(manifest.phones[0].sealingKey)
            && PublicKeyRules.isAcceptableEd25519(manifest.phones[0].uploadKey)
    }

    private static func hasValidGroups(_ groups: [ManifestGroupKey]) -> Bool {
        isAscending(groups.map { Array($0.group.utf8) }) && groups.allSatisfy { group in
            VS1TypeGroups.groups.contains(group.group)
                && group.groupEpoch >= 1
                && PublicKeyRules.isAcceptableX25519(group.publicKey)
        }
    }

    private static func hasValidGrants(_ grants: [ManifestGrant]) -> Bool {
        grants.count <= PhoneManifest.maxGrants
            && isAscending(grants.map { Array($0.grantId.networkBytes) })
            && grants.allSatisfy { $0.hash.count == hashSize }
            && areDistinct(grants.map(\.hash))
    }

    /// No key serves two roles, so a signature or a seal made for one role cannot count for another.
    private static func keysAreDistinct(_ manifest: PhoneManifest) -> Bool {
        var signing = [manifest.identityKey, manifest.phones[0].uploadKey]
        if manifest.changesIdentity {
            signing.append(manifest.previousIdentityKey)
        }
        return areDistinct(signing) && areDistinct(manifest.groups.map(\.publicKey) + [manifest.phones[0].sealingKey])
    }

    /// Strictly ascending by bytes, so nothing is listed twice.
    private static func isAscending(_ values: [[UInt8]]) -> Bool {
        zip(values, values.dropFirst()).allSatisfy { $0.lexicographicallyPrecedes($1) }
    }

    private static func areDistinct(_ values: [Data]) -> Bool {
        Set(values).count == values.count
    }
}
