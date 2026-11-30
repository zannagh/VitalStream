import CryptoKit
import Foundation

/// The phone's checks on a key manifest, mirroring the server's verifier. A manifest is accepted only if it is well
/// formed, names the paired user, is signed by its identity key, carries a valid cross-signature if it has one, and its
/// counter is at most one day ahead of the phone's clock. Against a pin it must then either keep the pinned identity
/// key and key epoch with a higher counter (the same counter only for the identical manifest), or present a new identity
/// key cross-signed by the pinned one, with the next key epoch and a higher counter. Everything else is refused.
public enum ManifestVerifier {
    /// How far a counter may run ahead of the phone's clock.
    public static let maxCounterLead: TimeInterval = 86_400

    /// Checks the manifest at first pairing against the fingerprints from the pairing QR code (or confirmed by the user).
    public static func verifyFirstUse(
        _ signed: Data,
        userId: UUID,
        identityFingerprint: Data,
        queueSigningFingerprint: Data,
        now: Date
    ) throws -> ManifestCheck {
        let manifest = try verifySignatures(signed, userId: userId, now: now)
        let identity = try Fingerprint.of(manifest.identityKey, role: .identity)
        let queueSigning = try Fingerprint.of(manifest.queueSigningKey, role: .queueSigning)
        guard ConstantTime.equals(identity, identityFingerprint),
              ConstantTime.equals(queueSigning, queueSigningFingerprint)
        else {
            throw ManifestRefusal.fingerprintMismatch
        }
        return ManifestCheck(manifest: manifest, outcome: .accepted, pin: pin(for: manifest, signed: signed))
    }

    /// Checks a manifest fetched at sync against the pin of the last accepted one.
    public static func verify(_ signed: Data, against pin: ManifestPin, now: Date) throws -> ManifestCheck {
        let manifest = try verifySignatures(signed, userId: pin.userId, now: now)
        let newPin = Self.pin(for: manifest, signed: signed)
        if ConstantTime.equals(manifest.identityKey, pin.identityKey) {
            let replay = manifest.counter == pin.counter && ConstantTime.equals(newPin.manifestHash, pin.manifestHash)
            guard manifest.keyEpoch == pin.keyEpoch, manifest.counter > pin.counter || replay else {
                throw ManifestRefusal.rollback
            }
            return ManifestCheck(manifest: manifest, outcome: .accepted, pin: newPin)
        }
        guard let previous = manifest.previousIdentityKey,
              ConstantTime.equals(previous, pin.identityKey),
              // Written as a subtraction: epochs are at least 1, so it cannot overflow, while `pin + 1` could trap.
              manifest.keyEpoch - 1 == pin.keyEpoch,
              manifest.counter > pin.counter
        else {
            throw ManifestRefusal.brokenChain
        }
        // A for-cause rotation hands its pin over only as a pending pin (see `ManifestCheck`).
        let outcome: ManifestOutcome = manifest.forCause ? .needsConfirmation : .identityRotated
        return ManifestCheck(manifest: manifest, outcome: outcome, pin: newPin)
    }

    private static func verifySignatures(_ signed: Data, userId: UUID, now: Date) throws -> KeyManifest {
        let parsed = try SignedManifest(parsing: signed)
        let manifest = parsed.manifest
        guard manifest.userId == userId else {
            throw ManifestRefusal.wrongUser
        }
        let limit = Int64(((now.timeIntervalSince1970 + maxCounterLead) * 1000).rounded(.down))
        guard manifest.counter <= limit else {
            throw ManifestRefusal.counterAhead
        }
        guard Ed25519Signature.isValid(parsed.signature, of: parsed.body, publicKey: manifest.identityKey) else {
            throw ManifestRefusal.badSignature
        }
        if let previous = manifest.previousIdentityKey, let signature = manifest.previousIdentitySignature {
            let message = try manifest.rotationMessage(previousIdentityKey: previous)
            guard Ed25519Signature.isValid(signature, of: message, publicKey: previous) else {
                throw ManifestRefusal.badCrossSignature
            }
        }
        return manifest
    }

    private static func pin(for manifest: KeyManifest, signed: Data) -> ManifestPin {
        ManifestPin(userId: manifest.userId, identityKey: manifest.identityKey, keyEpoch: manifest.keyEpoch,
                    counter: manifest.counter, manifestHash: Data(SHA256.hash(data: signed)))
    }
}
