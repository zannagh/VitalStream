import Foundation

/// What the slot's unconfirmed manifests lead to, by the same checks as on every other device. This phone's owner approved
/// each change when signing it, so a pending pin is released here.
enum PhoneManifestSlotRules {
    /// The pin once the server confirmed `run`, signed in this order after `base`. A correction repairs the future-dated
    /// manifests right before it; every other manifest is one step. Only the last is checked against `now`: the others
    /// were when they were signed.
    static func nextPin(_ run: [Data], _ userId: UUID, after base: PhoneManifestBase, now: Date?) throws -> PhoneManifestPin {
        let parts = try segments(run)
        var base = base
        var pin: PhoneManifestPin?
        for (index, part) in parts.enumerated() {
            let next = try apply(part, userId, after: base, now: index == parts.count - 1 ? now : nil)
            pin = next
            base = .confirmed(next)
        }
        guard let pin else {
            throw PhoneManifestSigningError.notWaiting
        }
        return pin
    }

    /// The newest signed manifest's pin, whatever its date: what a correction must follow.
    static func lastPin(_ slot: PhoneManifestSlot, _ userId: UUID) throws -> PhoneManifestPin {
        if !slot.unconfirmed.isEmpty {
            return try nextPin(slot.unconfirmed, userId, after: slot.base, now: nil)
        }
        guard case .confirmed(let pin) = slot.base else {
            throw PhoneManifestSigningError.nothingToCorrect
        }
        return pin
    }

    /// The time of the newest signed manifest, waiting or confirmed.
    static func lastTimeMs(_ slot: PhoneManifestSlot) throws -> Int64? {
        guard let waiting = slot.unconfirmed.last else {
            return slot.base.lastTimeMs
        }
        return try SignedPhoneManifest(parsing: waiting).manifest.signedAtMs
    }

    /// The waiting manifest with this counter, if there is one.
    static func waiting(at counter: Int64, in slot: PhoneManifestSlot) throws -> Data? {
        try slot.unconfirmed.first { try SignedPhoneManifest(parsing: $0).manifest.counter == counter }
    }

    /// Refuses a manifest that would make the run of future-dated ones longer than a correction may repair, and returns the
    /// count to keep once it is signed.
    static func requireRepairable(_ slot: PhoneManifestSlot, adding atMs: Int64, _ clock: SigningClock) throws -> FutureRunCount {
        var recent: [Int64] = []
        if case .confirmed(let pin) = slot.base {
            recent = pin.recent.map(\.signedAtMs)
        }
        recent += try slot.unconfirmed.map { try SignedPhoneManifest(parsing: $0).manifest.signedAtMs }
        let (count, next) = slot.futureRun.adding(atMs: atMs, recentMs: recent[...], nowMs: clock.nowMs, serverMs: clock.serverMs)
        guard count <= PhoneManifestCorrections.maxRun else {
            throw PhoneManifestSigningError.tooManyFuture
        }
        return next
    }

    /// Splits `run` into single manifests and corrections, each correction with the future-dated manifests right before it.
    /// Time never goes back, so those are always the last ones before it.
    private static func segments(_ run: [Data]) throws -> [[Data]] {
        var parts: [[Data]] = []
        var held: [(signed: Data, atMs: Int64)] = []
        for signed in run {
            let manifest = try SignedPhoneManifest(parsing: signed).manifest
            guard manifest.change == .timeCorrection else {
                held.append((signed, manifest.signedAtMs))
                continue
            }
            let future = held.reversed().prefix { $0.atMs - manifest.signedAtMs > PhoneManifestCorrections.leadMs }.count
            parts += held.dropLast(future).map { [$0.signed] }
            parts.append(held.suffix(future).map(\.signed) + [signed])
            held = []
        }
        return parts + held.map { [$0.signed] }
    }

    private static func apply(_ part: [Data], _ userId: UUID, after base: PhoneManifestBase, now: Date?) throws -> PhoneManifestPin {
        let last = try SignedPhoneManifest(parsing: part[part.count - 1]).manifest
        guard last.change == .timeCorrection else {
            return try step(part[0], userId, after: base, now: now)
        }
        let checked = now ?? Date(timeIntervalSince1970: TimeInterval(last.signedAtMs) / 1000)
        return try correctedPin(part, userId, after: base, now: checked)
    }

    private static func step(_ signed: Data, _ userId: UUID, after base: PhoneManifestBase, now: Date?) throws -> PhoneManifestPin {
        switch base {
        case .newAccount:
            return try PhoneManifestSteps.firstUse(signed, try genesis(signed, userId), now: now).pin
        case .serverKeys(let old, let pin):
            return try PhoneManifestSteps.handover(signed, oldSigned: old, oldPin: pin, now: now).pin
        case .confirmed(let pin):
            return try PhoneManifestSteps.next(signed, after: pin, now: now).pin
        }
    }

    private static func correctedPin(_ run: [Data], _ userId: UUID, after base: PhoneManifestBase, now: Date) throws -> PhoneManifestPin {
        let correction: PhoneManifestCorrection
        switch base {
        case .newAccount:
            correction = try PhoneManifestCorrections.verifyFirstUse(run, try genesis(run[0], userId), now: now)
        case .serverKeys(let old, let pin):
            correction = try PhoneManifestCorrections.verifyHandover(run, oldSigned: old, oldPin: pin, now: now)
        case .confirmed(let pin):
            correction = try PhoneManifestCorrections.verify(run, against: pin, now: now)
        }
        return correction.pendingPin.confirmedByOwner()
    }

    private static func genesis(_ signed: Data, _ userId: UUID) throws -> PhoneManifestFirstUse {
        let manifest = try SignedPhoneManifest(parsing: signed).manifest
        guard manifest.change == .genesis else {
            throw PhoneManifestRefusal.brokenChain
        }
        return PhoneManifestFirstUse(
            userId: userId, identityFingerprint: try Fingerprint.of(manifest.identityKey, role: .phoneIdentity),
            minKeyEpoch: 1, minCounter: 1)
    }
}
