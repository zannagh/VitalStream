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

    /// The kept manifest with this counter, waiting or lately confirmed, if there is one.
    static func stored(at counter: Int64, in slot: PhoneManifestSlot) throws -> Data? {
        try (slot.sent + slot.unconfirmed).last { try SignedPhoneManifest(parsing: $0).manifest.counter == counter }
    }

    /// The time for a correction: the phone's clock, or the last good manifest's time, an earlier correction's or the
    /// handover floor (`floorMs`) if later. Waiting manifests that are not future-dated must reach the server alone first,
    /// so every verifier can check the run as a whole.
    static func correctionTime(_ slot: PhoneManifestSlot, nowMs: Int64, floorMs: Int64?) throws -> Int64 {
        let waiting = try slot.unconfirmed.map { try SignedPhoneManifest(parsing: $0).manifest }
        let corrected = waiting.lastIndex { $0.change == .timeCorrection }
        let open = (corrected ?? -1) + 1
        let good = waiting[open...].prefix { !isFuture($0.signedAtMs, after: nowMs) }.count
        guard good == 0 else {
            throw PhoneManifestSigningError.confirmGoodFirst(Array(slot.unconfirmed[..<(open + good)]))
        }
        let times = openRunTimes(slot, waiting, from: corrected)
        let goodMs = times.filter { !isFuture($0, after: nowMs) }.max() ?? nowMs
        let atMs = max(nowMs, goodMs, floorMs ?? nowMs)
        guard times.allSatisfy({ !isFuture($0, after: nowMs) || isFuture($0, after: atMs) }),
              correctionTimes(slot, waiting, from: corrected).allSatisfy({ $0 <= atMs })
        else {
            throw PhoneManifestSigningError.correctionTooEarly
        }
        return atMs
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

    /// Splits `run` into single manifests and corrections. A correction takes every manifest since the one before it, as
    /// every verifier checks such a run as a whole.
    private static func segments(_ run: [Data]) throws -> [[Data]] {
        try segments(run) { try SignedPhoneManifest(parsing: $0).manifest.change == .timeCorrection }
    }

    /// The same split for any items, as the server splits a request (shared vector `vs1/manifest-segments.json`).
    static func segments<Item>(_ items: [Item], isCorrection: (Item) throws -> Bool) rethrows -> [[Item]] {
        var parts: [[Item]] = []
        var held: [Item] = []
        for item in items {
            held.append(item)
            if try isCorrection(item) {
                parts.append(held)
                held = []
            }
        }
        return parts + held.map { [$0] }
    }

    /// The times a new correction must respect: from the last waiting correction on, which repaired everything before it,
    /// or the pin's recent ones and every waiting one.
    private static func openRunTimes(_ slot: PhoneManifestSlot, _ waiting: [PhoneManifest], from corrected: Int?) -> [Int64] {
        if let corrected {
            return waiting[corrected...].map(\.signedAtMs)
        }
        guard case .confirmed(let pin) = slot.base else {
            return waiting.map(\.signedAtMs)
        }
        return pin.recent.map(\.signedAtMs) + waiting.map(\.signedAtMs)
    }

    /// The times of earlier corrections a new one must not be dated before, also when the clock fell back below them.
    private static func correctionTimes(_ slot: PhoneManifestSlot, _ waiting: [PhoneManifest], from corrected: Int?) -> [Int64] {
        if let corrected {
            return [waiting[corrected].signedAtMs]
        }
        guard case .confirmed(let pin) = slot.base else {
            return []
        }
        return pin.recent.filter { $0.change == .timeCorrection }.map(\.signedAtMs)
    }

    private static func isFuture(_ atMs: Int64, after referenceMs: Int64) -> Bool {
        atMs - referenceMs > PhoneManifestCorrections.leadMs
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
