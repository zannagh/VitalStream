import CryptoKit
import Foundation

/// Signs manifests with keys only a phone holds. Nothing in the app calls it yet.
///
/// CryptoKit's signatures differ each time, so signing one manifest twice would split the hash chain. The signed bytes
/// are therefore stored before they are returned, and asking again (after a crash) returns the stored ones.
enum PhoneManifestSigner {
    static func sign(
        _ manifest: PhoneManifest,
        identityKey: Curve25519.Signing.PrivateKey,
        previousIdentityKey: Curve25519.Signing.PrivateKey? = nil,
        outbox: any PhoneManifestOutbox
    ) throws -> Data {
        guard identityKey.publicKey.rawRepresentation == manifest.identityKey else {
            throw VS1Error.unacceptableKey
        }
        if let last = try outbox.load() {
            let stored = try SignedPhoneManifest(parsing: last)
            if isSame(stored.manifest, manifest, previousIdentityKey) {
                return last
            }
            guard manifest.counter - 1 == stored.manifest.counter,
                  manifest.previousHash == Data(SHA256.hash(data: last))
            else {
                throw PhoneManifestSigningError.conflictsWithOutbox
            }
        }
        let signed = try makeSigned(manifest, identityKey, previousIdentityKey)
        try outbox.save(signed)
        return signed
    }

    /// The same manifest but for the previous key's signature, which also differs each time.
    private static func isSame(_ stored: PhoneManifest, _ asked: PhoneManifest, _ previous: Curve25519.Signing.PrivateKey?) -> Bool {
        var asked = asked
        asked.previousIdentityKey = previous?.publicKey.rawRepresentation ?? Data()
        asked.previousIdentitySignature = stored.previousIdentitySignature
        return stored == asked
    }

    private static func makeSigned(
        _ manifest: PhoneManifest, _ identityKey: Curve25519.Signing.PrivateKey, _ previous: Curve25519.Signing.PrivateKey?
    ) throws -> Data {
        var signed = manifest
        if let previous {
            signed.previousIdentityKey = previous.publicKey.rawRepresentation
            signed.previousIdentitySignature = try previous.signature(for: try signed.changeMessage())
        }
        let body = try signed.body()
        guard try PhoneManifestVerifier.hasValidCrossSignature(signed) else {
            throw VS1Error.unacceptableKey
        }
        return try SignedPhoneManifest.encode(body: body, signature: try identityKey.signature(for: body))
    }
}
