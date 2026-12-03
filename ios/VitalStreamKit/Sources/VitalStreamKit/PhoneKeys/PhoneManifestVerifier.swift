import CryptoKit
import Foundation

/// Checks a phone-signed manifest. Each one must follow directly from the pinned one: next counter, hash of the one
/// before, same identity key or a change the old key signed. The old format is never accepted here.
public enum PhoneManifestVerifier {
    /// How far the signing time may run ahead of the clock.
    public static let maxClockLead: TimeInterval = 86_400

    public static func verifyFirstUse(_ signed: Data, _ firstUse: PhoneManifestFirstUse, now: Date) throws -> PhoneManifestCheck {
        let manifest = try verifySignatures(signed, userId: firstUse.userId, now: now)
        let fingerprint = try Fingerprint.of(manifest.identityKey, role: .phoneIdentity)
        try require(ConstantTime.equals(fingerprint, firstUse.identityFingerprint), .fingerprintMismatch)
        try require(manifest.keyEpoch >= firstUse.minKeyEpoch && manifest.counter >= firstUse.minCounter, .rollback)
        return try checked(manifest, signed, marks: [], outcome: .accepted)
    }

    public static func verify(_ signed: Data, against pin: PhoneManifestPin, now: Date) throws -> PhoneManifestCheck {
        let manifest = try verifySignatures(signed, userId: pin.userId, now: now)
        if ConstantTime.equals(hash(signed), pin.manifestHash) {
            return PhoneManifestCheck(manifest: manifest, outcome: .accepted, pin: pin)
        }
        try requireNext(manifest, counter: pin.counter, hash: pin.manifestHash)
        try require(manifest.signedAtMs >= pin.signedAtMs, .rollback)
        switch manifest.change {
        case .none:
            try require(manifest.keyEpoch == pin.keyEpoch && manifest.identityKey == pin.identityKey, .brokenChain)
        case .rotation, .rotationForCause:
            try require(changes(manifest, from: pin.identityKey, keyEpoch: pin.keyEpoch), .brokenChain)
        case .genesis, .handover:
            throw PhoneManifestRefusal.brokenChain
        }
        return try checked(manifest, signed, marks: pin.groups, outcome: outcome(of: manifest.change))
    }

    /// Checks the one step from server keys to phone keys. The server held the old identity key, so its signature alone
    /// proves little: the result always needs the owner's confirmation. `oldSigned` is the manifest `oldPin` was made from.
    public static func verifyHandover(_ signed: Data, oldSigned: Data, oldPin: ManifestPin, now: Date) throws -> PhoneManifestCheck {
        let manifest = try verifySignatures(signed, userId: oldPin.userId, now: now)
        try require(ConstantTime.equals(hash(oldSigned), oldPin.manifestHash), .brokenChain)
        guard let old = try? SignedManifest(parsing: oldSigned).manifest else {
            throw PhoneManifestRefusal.brokenChain
        }
        try requireNext(manifest, counter: oldPin.counter, hash: oldPin.manifestHash)
        try require(
            manifest.change == .handover && changes(manifest, from: oldPin.identityKey, keyEpoch: oldPin.keyEpoch)
                && !uses(manifest, key: old.queueSigningKey),
            .brokenChain
        )
        return try checked(manifest, signed, marks: old.groups, outcome: .needsConfirmation)
    }

    static func hasValidCrossSignature(_ manifest: PhoneManifest) throws -> Bool {
        guard manifest.changesIdentity else {
            return true
        }
        return Ed25519Signature.isValid(manifest.previousIdentitySignature, of: try manifest.changeMessage(),
                                        publicKey: manifest.previousIdentityKey)
    }

    private static func verifySignatures(_ signed: Data, userId: UUID, now: Date) throws -> PhoneManifest {
        let parsed = try SignedPhoneManifest(parsing: signed)
        let manifest = parsed.manifest
        try require(manifest.userId == userId, .wrongUser)
        let limit = Int64(((now.timeIntervalSince1970 + maxClockLead) * 1000).rounded(.down))
        try require(manifest.signedAtMs <= limit, .clockAhead)
        try require(Ed25519Signature.isValid(parsed.signature, of: parsed.body, publicKey: manifest.identityKey), .badSignature)
        try require(try hasValidCrossSignature(manifest), .badCrossSignature)
        return manifest
    }

    private static func requireNext(_ manifest: PhoneManifest, counter: Int64, hash: Data) throws {
        try require(manifest.counter > counter, .rollback)
        // Counters are at least 1, so the subtraction cannot overflow while "counter + 1" could trap.
        try require(manifest.counter - 1 == counter, .gap)
        try require(ConstantTime.equals(manifest.previousHash, hash), .brokenChain)
    }

    private static func changes(_ manifest: PhoneManifest, from identity: Data, keyEpoch: Int64) -> Bool {
        manifest.previousIdentityKey == identity && manifest.keyEpoch - 1 == keyEpoch
    }

    private static func uses(_ manifest: PhoneManifest, key: Data) -> Bool {
        manifest.identityKey == key || manifest.phones.contains { $0.uploadKey == key }
    }

    private static func outcome(of change: KeyChangeKind) -> ManifestOutcome {
        switch change {
        case .none: .accepted
        case .rotation: .identityRotated
        case .genesis, .handover, .rotationForCause: .needsConfirmation
        }
    }

    private static func checked(
        _ manifest: PhoneManifest, _ signed: Data, marks: [ManifestGroupKey], outcome: ManifestOutcome
    ) throws -> PhoneManifestCheck {
        let groups = try GroupKeyMarks.advance(marks, with: manifest.groups, mustBeNew: manifest.changesIdentity)
        let pin = PhoneManifestPin(userId: manifest.userId, identityKey: manifest.identityKey, keyEpoch: manifest.keyEpoch,
                                   counter: manifest.counter, signedAtMs: manifest.signedAtMs,
                                   manifestHash: hash(signed), groups: groups)
        return PhoneManifestCheck(manifest: manifest, outcome: outcome, pin: pin)
    }

    private static func hash(_ signed: Data) -> Data {
        Data(SHA256.hash(data: signed))
    }

    private static func require(_ condition: Bool, _ refusal: PhoneManifestRefusal) throws {
        guard condition else {
            throw refusal
        }
    }
}
