import Foundation

/// What the slot's unconfirmed manifests lead to, by the same checks as on every other device. This phone's owner approved
/// each change when signing it, so a pending pin is released here.
enum PhoneManifestSlotRules {
    /// The pin once the server confirmed `run`: one manifest, or future-dated ones and their correction.
    static func nextPin(_ run: [Data], _ userId: UUID, after base: PhoneManifestBase, now: Date) throws -> PhoneManifestPin {
        guard let last = run.last else {
            throw PhoneManifestSigningError.notWaiting
        }
        if try SignedPhoneManifest(parsing: last).manifest.change == .timeCorrection {
            return try correctedPin(run, userId, after: base, now: now)
        }
        guard run.count == 1 else {
            throw PhoneManifestRefusal.brokenChain
        }
        return try step(last, userId, after: base, now: now)
    }

    /// The newest signed manifest's pin, whatever its date: what a correction must follow.
    static func lastPin(_ slot: PhoneManifestSlot, _ userId: UUID) throws -> PhoneManifestPin {
        if let waiting = slot.unconfirmed.last {
            return try step(waiting, userId, after: slot.base, now: nil)
        }
        guard case .confirmed(let pin) = slot.base else {
            throw PhoneManifestSigningError.nothingToCorrect
        }
        return pin
    }

    /// Refuses a manifest that would make the run of future-dated ones longer than a correction may repair. "Future" is
    /// measured against the earlier of the phone's and the server's clock, as the correction would be dated. Without a server
    /// time there is no second clock: every manifest signed in a row without one counts as future.
    static func requireRepairable(_ slot: PhoneManifestSlot, adding atMs: Int64, _ clock: SigningClock) throws {
        var future = slot.signedWithoutServer + 1
        if case .confirmed(let pin) = slot.base {
            let reference = min(clock.nowMs, clock.serverMs ?? clock.nowMs)
            let times = pin.recent.map(\.signedAtMs) + [atMs]
            future = max(future, times.reversed().prefix { $0 - reference > PhoneManifestCorrections.leadMs }.count)
        }
        if clock.serverMs != nil {
            future = max(future - slot.signedWithoutServer, 0)
        }
        guard future <= PhoneManifestCorrections.maxRun else {
            throw PhoneManifestSigningError.tooManyFuture
        }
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
