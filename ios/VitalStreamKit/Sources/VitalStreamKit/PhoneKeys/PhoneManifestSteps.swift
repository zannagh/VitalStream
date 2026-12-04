import CryptoKit
import Foundation

/// The rules for one manifest. A nil clock leaves out the date bound: only a time correction's run does that.
enum PhoneManifestSteps {
    static func firstUse(_ signed: Data, _ firstUse: PhoneManifestFirstUse, now: Date?) throws -> VerifiedManifest {
        let manifest = try verifySignatures(signed, userId: firstUse.userId, now: now)
        // A correction is only ever checked with the run it corrects.
        try require(manifest.change != .timeCorrection, .badCorrection)
        let fingerprint = try Fingerprint.of(manifest.identityKey, role: .phoneIdentity)
        try require(ConstantTime.equals(fingerprint, firstUse.identityFingerprint), .fingerprintMismatch)
        try require(manifest.keyEpoch >= firstUse.minKeyEpoch && manifest.counter >= firstUse.minCounter, .rollback)
        return try accept(manifest, signed, known: .empty, recent: [], before: .nothing, notBeforeMs: nil)
    }

    static func handover(_ signed: Data, oldSigned: Data, oldPin: ManifestPin, now: Date?) throws -> VerifiedManifest {
        let manifest = try verifySignatures(signed, userId: oldPin.userId, now: now)
        try require(ConstantTime.equals(hash(oldSigned), oldPin.manifestHash), .brokenChain)
        guard let old = try? SignedManifest(parsing: oldSigned).manifest else {
            throw PhoneManifestRefusal.brokenChain
        }
        try requireNext(manifest, counter: oldPin.counter, hash: oldPin.manifestHash)
        try require(
            manifest.change == .handover && changes(manifest, from: oldPin.identityKey, keyEpoch: oldPin.keyEpoch),
            .brokenChain
        )
        // The old counter follows the server's clock in milliseconds and may lead it by a day: no correction goes below that.
        let floor = oldPin.counter - PhoneManifestCorrections.leadMs
        return try accept(manifest, signed, known: KeyHistory(of: old), recent: [], before: ManifestContent(of: old), notBeforeMs: floor)
    }

    static func next(_ signed: Data, after pin: PhoneManifestPin, now: Date?) throws -> VerifiedManifest {
        let manifest = try verifySignatures(signed, userId: pin.userId, now: now)
        try requireNext(manifest, counter: pin.counter, hash: pin.manifestHash)
        try require(manifest.change != .timeCorrection, .badCorrection)
        try require(manifest.signedAtMs >= pin.signedAtMs, .rollback)
        switch manifest.change {
        case .none:
            try require(manifest.keyEpoch == pin.keyEpoch && manifest.identityKey == pin.identityKey, .brokenChain)
        case .rotation, .rotationForCause:
            try require(changes(manifest, from: pin.identityKey, keyEpoch: pin.keyEpoch), .brokenChain)
        case .genesis, .handover, .timeCorrection:
            throw PhoneManifestRefusal.brokenChain
        }
        return try accept(manifest, signed, known: KeyHistory(of: pin), recent: pin.recent, before: ManifestContent(of: pin),
                          notBeforeMs: pin.notBeforeMs)
    }

    /// Checks signatures, account and place in the chain of a correction; the caller checks what it corrects.
    static func correction(_ signed: Data, after pin: PhoneManifestPin, now: Date) throws -> PhoneManifest {
        let manifest = try verifySignatures(signed, userId: pin.userId, now: now)
        try requireNext(manifest, counter: pin.counter, hash: pin.manifestHash)
        return manifest
    }

    /// Adds the manifest to what is known: `recent` are the steps it follows, after `before`; `notBeforeMs` is carried on.
    static func accept(
        _ manifest: PhoneManifest, _ signed: Data, known: KeyHistory, recent: [ManifestStep], before: ManifestContent,
        notBeforeMs: Int64?
    ) throws -> VerifiedManifest {
        let history = try known.advance(with: manifest)
        let times = recent + [before.step(to: manifest)]
        let pin = PhoneManifestPin(
            userId: manifest.userId, identityKey: manifest.identityKey, keyEpoch: manifest.keyEpoch, counter: manifest.counter,
            signedAtMs: manifest.signedAtMs, manifestHash: hash(signed), phone: manifest.phones[0], groups: history.groups,
            listed: manifest.groups, grants: manifest.grants, recent: Array(times.suffix(PhoneManifestCorrections.maxRun + 1)), notBeforeMs: notBeforeMs,
            usedKeys: history.usedKeys)
        return VerifiedManifest(manifest: manifest, pin: pin)
    }

    static func verifySignatures(_ signed: Data, userId: UUID, now: Date?) throws -> PhoneManifest {
        let parsed = try SignedPhoneManifest(parsing: signed)
        let manifest = parsed.manifest
        try require(manifest.userId == userId, .wrongUser)
        if let now {
            let limit = Int64(((now.timeIntervalSince1970 + PhoneManifestVerifier.maxClockLead) * 1000).rounded(.down))
            try require(manifest.signedAtMs <= limit, .clockAhead)
        }
        try require(Ed25519Signature.isValid(parsed.signature, of: parsed.body, publicKey: manifest.identityKey), .badSignature)
        try require(try hasValidCrossSignature(manifest), .badCrossSignature)
        return manifest
    }

    static func hash(_ signed: Data) -> Data {
        Data(SHA256.hash(data: signed))
    }

    static func require(_ condition: Bool, _ refusal: PhoneManifestRefusal) throws {
        guard condition else {
            throw refusal
        }
    }

    private static func hasValidCrossSignature(_ manifest: PhoneManifest) throws -> Bool {
        guard manifest.changesIdentity else {
            return true
        }
        return Ed25519Signature.isValid(manifest.previousIdentitySignature, of: try manifest.changeMessage(),
                                        publicKey: manifest.previousIdentityKey)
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
}
