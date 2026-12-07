import CryptoKit
import Foundation

/// Signs manifests with keys only a phone holds. Nothing in the app calls it yet.
///
/// CryptoKit's signatures differ each time, so signing one manifest twice would split the hash chain. Each account has one
/// slot: a manifest gets its time, is checked as every other device will check it, then stored, then returned. Signing it
/// again gives back the same bytes. Up to 16 manifests may wait for the server, each built on the one before.
enum PhoneManifestSigner {
    /// The signing time comes from `clock`, not from `manifest`. Throws `askOwner` when the owner must confirm the date.
    static func sign(
        _ manifest: PhoneManifest,
        identityKey: Curve25519.Signing.PrivateKey,
        previousIdentityKey: Curve25519.Signing.PrivateKey? = nil,
        slots: any PhoneManifestSlots,
        clock: SigningClock
    ) throws -> Data {
        try sign(
            manifest, identityKey: identityKey, keyChange: previousIdentityKey.map(KeyChangeSigner.init(key:)), slots: slots,
            clock: clock)
    }

    /// As `sign`, with the old identity key's part given as a `KeyChangeSigner`.
    static func sign(
        _ manifest: PhoneManifest,
        identityKey: Curve25519.Signing.PrivateKey,
        keyChange previousIdentityKey: KeyChangeSigner?,
        slots: any PhoneManifestSlots,
        clock: SigningClock
    ) throws -> Data {
        guard identityKey.publicKey.rawRepresentation == manifest.identityKey, manifest.change != .timeCorrection else {
            throw VS1Error.unacceptableKey
        }
        return try slots.update(manifest.userId) { slot in
            if let stored = try PhoneManifestSlotRules.stored(at: manifest.counter, in: slot) {
                if isSame(try SignedPhoneManifest(parsing: stored).manifest, manifest, previousIdentityKey) {
                    return stored
                }
                if slot.unconfirmed.contains(stored) {
                    throw PhoneManifestSigningError.awaitingConfirmation
                }
            }
            let lastMs = try PhoneManifestSlotRules.lastTimeMs(slot)
            guard slot.unconfirmed.count < PhoneManifestCorrections.maxRun else {
                let repair = SigningTime.decide(nowMs: clock.nowMs, serverMs: clock.serverMs, lastMs: lastMs) == .repair
                throw repair ? PhoneManifestSigningError.needsCorrection : PhoneManifestSigningError.tooManyWaiting
            }
            var timed = manifest
            timed.signedAtMs = try signingTime(after: lastMs, for: manifest, previousIdentityKey, clock)
            let futureRun = try PhoneManifestSlotRules.requireRepairable(slot, adding: timed.signedAtMs, clock)
            let signed = try makeSigned(timed, identityKey, previousIdentityKey)
            _ = try PhoneManifestSlotRules.nextPin(slot.unconfirmed + [signed], manifest.userId, after: slot.base, now: clock.now)
            slot.unconfirmed.append(signed)
            slot.futureRun = futureRun
            return signed
        }
    }

    /// Repairs future-dated manifests, confirmed or waiting. Always needs the owner. Returns everything to send, in order.
    /// Throws `confirmGoodFirst` while manifests that are not future-dated wait before the future ones.
    static func correctTime(
        userId: UUID, identityKey: Curve25519.Signing.PrivateKey, slots: any PhoneManifestSlots, clock: SigningClock
    ) throws -> [Data] {
        try slots.update(userId) { slot in
            if let waiting = slot.unconfirmed.last, try SignedPhoneManifest(parsing: waiting).manifest.change == .timeCorrection {
                return slot.unconfirmed
            }
            let last = try PhoneManifestSlotRules.lastPin(slot, userId)
            guard identityKey.publicKey.rawRepresentation == last.identityKey else {
                throw VS1Error.unacceptableKey
            }
            guard SigningTime.decide(nowMs: clock.nowMs, serverMs: clock.serverMs, lastMs: last.signedAtMs) == .repair,
                  last.counter < .max
            else {
                throw PhoneManifestSigningError.nothingToCorrect
            }
            let atMs = try PhoneManifestSlotRules.correctionTime(slot, nowMs: clock.nowMs, floorMs: last.notBeforeMs)
            let run = slot.unconfirmed + [try makeSigned(try correction(after: last, atMs: atMs, clock), identityKey, nil)]
            _ = try PhoneManifestSlotRules.nextPin(run, userId, after: slot.base, now: clock.now)
            slot.unconfirmed = run
            slot.futureRun = FutureRunCount()
            return run
        }
    }

    /// Call once the server has stored everything up to `signed`. Moves the slot on, so the next manifest follows from it,
    /// and keeps the bytes to send again. Confirming a manifest that is already confirmed does nothing.
    static func confirm(_ signed: Data, userId: UUID, slots: any PhoneManifestSlots, now: Date) throws {
        try slots.update(userId) { slot in
            if slot.sent.contains(signed) {
                return
            }
            if case .confirmed(let pin) = slot.base, pin.manifestHash == PhoneManifestSteps.hash(signed) {
                return
            }
            guard let index = slot.unconfirmed.firstIndex(of: signed) else {
                throw PhoneManifestSigningError.notWaiting
            }
            let done = Array(slot.unconfirmed[...index])
            slot.base = .confirmed(try PhoneManifestSlotRules.nextPin(done, userId, after: slot.base, now: now))
            slot.sent = Array((slot.sent + done).suffix(PhoneManifestSlot.keptSent))
            slot.unconfirmed.removeFirst(done.count)
        }
    }

    private static func signingTime(
        after last: Int64?, for manifest: PhoneManifest, _ previous: KeyChangeSigner?, _ clock: SigningClock
    ) throws -> Int64 {
        switch SigningTime.decide(nowMs: clock.nowMs, serverMs: clock.serverMs, lastMs: last) {
        case .sign(let at):
            return at
        case .ask(let at, let reasons):
            try requireYes(TimeQuestion(purpose: .signing, shownAtMs: at, reasons: reasons, counter: manifest.counter,
                                        askedAtMs: clock.nowMs, manifestDigest: try digest(manifest, previous)), clock)
            return at
        case .repair:
            throw PhoneManifestSigningError.needsCorrection
        case .unusable:
            throw PhoneManifestSigningError.clockUnusable
        }
    }

    /// The same content at `atMs`. The owner is asked even when the server agrees, with today and that date apart.
    private static func correction(after last: PhoneManifestPin, atMs: Int64, _ clock: SigningClock) throws -> PhoneManifest {
        var reasons: [SigningTimeReason] = []
        if case .ask(_, let found) = SigningTime.decide(nowMs: clock.nowMs, serverMs: clock.serverMs, lastMs: clock.nowMs) {
            reasons = found
        }
        let correction = PhoneManifest(
            userId: last.userId, keyEpoch: last.keyEpoch, counter: last.counter + 1, signedAtMs: atMs,
            previousHash: last.manifestHash, change: .timeCorrection, identityKey: last.identityKey,
            signingPhoneId: last.phone.phoneId, phones: [last.phone], groups: last.listed, grants: last.grants)
        try requireYes(TimeQuestion(purpose: .correction, shownAtMs: clock.nowMs, reasons: reasons, counter: correction.counter,
                                    askedAtMs: clock.nowMs, manifestDigest: try digest(correction, nil), datedAtMs: atMs), clock)
        return correction
    }

    /// What the owner agrees to: the manifest as it will be signed, without the time and the previous key's signature.
    private static func digest(_ manifest: PhoneManifest, _ previous: KeyChangeSigner?) throws -> Data {
        var fixed = prepared(manifest, previous)
        fixed.signedAtMs = 1
        if previous != nil {
            fixed.previousIdentitySignature = Data(count: Ed25519Signature.signatureSize)
        }
        return PhoneManifestSteps.hash(try fixed.body())
    }

    /// The previous key always comes from the signer's argument, never from the manifest given.
    private static func prepared(_ manifest: PhoneManifest, _ previous: KeyChangeSigner?) -> PhoneManifest {
        var prepared = manifest
        prepared.previousIdentityKey = previous?.publicKey ?? Data()
        prepared.previousIdentitySignature = Data()
        return prepared
    }

    private static func requireYes(_ question: TimeQuestion, _ clock: SigningClock) throws {
        guard let confirmation = clock.confirmation, confirmation.covers(question, nowMs: clock.nowMs) else {
            throw PhoneManifestSigningError.askOwner(question)
        }
    }

    /// The same manifest but for its time and the previous key's signature, which the signer sets.
    private static func isSame(_ stored: PhoneManifest, _ asked: PhoneManifest, _ previous: KeyChangeSigner?) -> Bool {
        var asked = prepared(asked, previous)
        asked.signedAtMs = stored.signedAtMs
        asked.previousIdentitySignature = stored.previousIdentitySignature
        return stored == asked
    }

    private static func makeSigned(
        _ manifest: PhoneManifest, _ identityKey: Curve25519.Signing.PrivateKey, _ previous: KeyChangeSigner?
    ) throws -> Data {
        var signed = prepared(manifest, previous)
        if let previous {
            signed.previousIdentitySignature = try previous.signature(for: try signed.changeMessage())
        }
        let body = try signed.body()
        return try SignedPhoneManifest.encode(body: body, signature: try identityKey.signature(for: body))
    }
}
