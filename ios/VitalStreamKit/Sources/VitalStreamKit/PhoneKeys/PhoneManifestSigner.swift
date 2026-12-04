import CryptoKit
import Foundation

/// Signs manifests with keys only a phone holds. Nothing in the app calls it yet.
///
/// CryptoKit's signatures differ each time, so signing one manifest twice would split the hash chain. Each account has one
/// slot: a manifest is checked as every other device will check it, then stored, then returned. Until the server confirms
/// it, the slot gives back the same bytes and signs nothing else.
enum PhoneManifestSigner {
    static func sign(
        _ manifest: PhoneManifest,
        identityKey: Curve25519.Signing.PrivateKey,
        previousIdentityKey: Curve25519.Signing.PrivateKey? = nil,
        slots: any PhoneManifestSlots,
        now: Date
    ) throws -> Data {
        guard identityKey.publicKey.rawRepresentation == manifest.identityKey else {
            throw VS1Error.unacceptableKey
        }
        return try slots.update(manifest.userId) { slot in
            if let waiting = slot.unconfirmed {
                guard isSame(try SignedPhoneManifest(parsing: waiting).manifest, manifest, previousIdentityKey) else {
                    throw PhoneManifestSigningError.awaitingConfirmation
                }
                return waiting
            }
            let signed = try makeSigned(manifest, identityKey, previousIdentityKey)
            _ = try nextPin(signed, manifest.userId, after: slot.base, now: now)
            slot.unconfirmed = signed
            return signed
        }
    }

    /// Call once the server has stored `signed`. Moves the slot on, so the next manifest follows from it. Confirming the
    /// same bytes again does nothing.
    static func confirm(_ signed: Data, userId: UUID, slots: any PhoneManifestSlots, now: Date) throws {
        try slots.update(userId) { slot in
            if case .confirmed(let pin) = slot.base, pin.manifestHash == Data(SHA256.hash(data: signed)) {
                return
            }
            guard slot.unconfirmed == signed else {
                throw PhoneManifestSigningError.notWaiting
            }
            slot = PhoneManifestSlot(base: .confirmed(try nextPin(signed, userId, after: slot.base, now: now)), unconfirmed: nil)
        }
    }

    /// The same checks as on every other device. This phone's owner approved the change when signing it.
    private static func nextPin(_ signed: Data, _ userId: UUID, after base: PhoneManifestBase, now: Date) throws -> PhoneManifestPin {
        let check: PhoneManifestCheck
        switch base {
        case .newAccount:
            let manifest = try SignedPhoneManifest(parsing: signed).manifest
            guard manifest.change == .genesis else {
                throw PhoneManifestRefusal.brokenChain
            }
            check = try PhoneManifestVerifier.verifyFirstUse(signed, PhoneManifestFirstUse(
                userId: userId, identityFingerprint: try Fingerprint.of(manifest.identityKey, role: .phoneIdentity),
                minKeyEpoch: 1, minCounter: 1), now: now)
        case .serverKeys(let old, let pin):
            check = try PhoneManifestVerifier.verifyHandover(signed, oldSigned: old, oldPin: pin, now: now)
        case .confirmed(let pin):
            check = try PhoneManifestVerifier.verify(signed, against: pin, now: now)
        }
        guard let pin = check.pin ?? check.pendingPin?.confirmedByOwner() else {
            throw PhoneManifestRefusal.brokenChain
        }
        return pin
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
        return try SignedPhoneManifest.encode(body: body, signature: try identityKey.signature(for: body))
    }
}
