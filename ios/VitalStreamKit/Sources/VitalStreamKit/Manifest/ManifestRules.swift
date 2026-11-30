import Foundation

/// The structural rules of a manifest, the same on server and phone: epochs and counter at least 1, every key passes
/// `PublicKeyRules`, the queue-signing key differs from both identity keys, the previous key and its signature come
/// together (32 and 64 bytes), `for_cause` only with a previous key, and groups are known, strictly ascending by ordinal
/// name, with epochs at least 1.
enum ManifestRules {
    static func validate(_ manifest: KeyManifest) throws {
        let hasPrevious = manifest.previousIdentityKey != nil
        guard manifest.keyEpoch >= 1, manifest.counter >= 1,
              PublicKeyRules.isAcceptableEd25519(manifest.identityKey),
              PublicKeyRules.isAcceptableEd25519(manifest.queueSigningKey),
              manifest.queueSigningKey != manifest.identityKey,
              hasPrevious == (manifest.previousIdentitySignature != nil),
              !manifest.forCause || hasPrevious,
              !hasPrevious || isValidPrevious(manifest)
        else {
            throw ManifestRefusal.malformed
        }
        try validateGroups(manifest.groups)
    }

    private static func isValidPrevious(_ manifest: KeyManifest) -> Bool {
        guard let previous = manifest.previousIdentityKey, let signature = manifest.previousIdentitySignature else {
            return false
        }
        return PublicKeyRules.isAcceptableEd25519(previous)
            && signature.count == Ed25519Signature.signatureSize
            && previous != manifest.identityKey
            && previous != manifest.queueSigningKey
    }

    private static func validateGroups(_ groups: [ManifestGroupKey]) throws {
        var previous: [UInt8]?
        for group in groups {
            let name = Array(group.group.utf8)
            guard VS1TypeGroups.groups.contains(group.group),
                  previous.map({ $0.lexicographicallyPrecedes(name) }) ?? true,
                  group.groupEpoch >= 1,
                  PublicKeyRules.isAcceptableX25519(group.publicKey)
            else {
                throw ManifestRefusal.malformed
            }
            previous = name
        }
    }
}
