import CryptoKit
import Foundation

/// Signs manifests with keys only a phone holds. Nothing in the app calls it yet.
enum PhoneManifestSigner {
    static func sign(
        _ manifest: PhoneManifest,
        identityKey: Curve25519.Signing.PrivateKey,
        previousIdentityKey: Curve25519.Signing.PrivateKey? = nil
    ) throws -> Data {
        var signed = manifest
        if let previousIdentityKey {
            signed.previousIdentityKey = previousIdentityKey.publicKey.rawRepresentation
            signed.previousIdentitySignature = try previousIdentityKey.signature(for: try signed.changeMessage())
        }
        let body = try signed.body()
        guard identityKey.publicKey.rawRepresentation == signed.identityKey,
              try PhoneManifestVerifier.hasValidCrossSignature(signed)
        else {
            throw VS1Error.unacceptableKey
        }
        return try SignedPhoneManifest.encode(body: body, signature: try identityKey.signature(for: body))
    }
}
