import Foundation

/// Checks a run of future-dated manifests that ends with a time correction. Nothing of it is accepted before the closing
/// correction is valid and the owner agreed. "Future" means more than a day after the correction's own time, so a device
/// whose clock is wrong decides the same as every other one.
public enum PhoneManifestCorrections {
    /// How many future-dated manifests one correction may repair.
    public static let maxRun = 16
    private static let leadMs = Int64(PhoneManifestVerifier.maxClockLead * 1000)

    /// Checks a run that follows from the pinned manifest, which may itself be future-dated.
    public static func verify(_ run: [Data], against pin: PhoneManifestPin, now: Date) throws -> PhoneManifestCorrection {
        try requireShape(run, minimum: 1)
        return try finish(run[...], pin, known: pin.recent, steps: [], now: now)
    }

    /// Checks a run that starts with the handover from server keys.
    public static func verifyHandover(_ run: [Data], oldSigned: Data, oldPin: ManifestPin, now: Date) throws -> PhoneManifestCorrection {
        try requireShape(run, minimum: 2)
        let first = try PhoneManifestSteps.handover(run[0], oldSigned: oldSigned, oldPin: oldPin, now: nil)
        let old = ManifestContent(of: try SignedManifest(parsing: oldSigned).manifest)
        return try finish(run.dropFirst(), first.pin, known: [], steps: [old.step(to: first.manifest)], now: now)
    }

    /// Checks a run that starts with the first manifest this device sees.
    public static func verifyFirstUse(_ run: [Data], _ firstUse: PhoneManifestFirstUse, now: Date) throws -> PhoneManifestCorrection {
        try requireShape(run, minimum: 2)
        let first = try PhoneManifestSteps.firstUse(run[0], firstUse, now: nil)
        try PhoneManifestSteps.require(first.manifest.change != .timeCorrection, .badCorrection)
        return try finish(run.dropFirst(), first.pin, known: [], steps: [ManifestContent.nothing.step(to: first.manifest)], now: now)
    }

    private static func requireShape(_ run: [Data], minimum: Int) throws {
        try PhoneManifestSteps.require(run.count <= maxRun + 1, .runTooLong)
        guard run.count >= minimum, let last = run.last else {
            throw PhoneManifestRefusal.badCorrection
        }
        try PhoneManifestSteps.require(try SignedPhoneManifest(parsing: last).manifest.change == .timeCorrection, .badCorrection)
    }

    /// `steps` are the manifests of the run already taken; `known` the times accepted before it.
    private static func finish(
        _ rest: ArraySlice<Data>, _ start: PhoneManifestPin, known: [ManifestTime], steps: [CorrectionStep], now: Date
    ) throws -> PhoneManifestCorrection {
        guard let last = rest.last else {
            throw PhoneManifestRefusal.badCorrection
        }
        var pin = start
        var steps = steps
        for signed in rest.dropLast() {
            let next = try PhoneManifestSteps.next(signed, after: pin, now: nil)
            steps.append(ManifestContent(of: pin).step(to: next.manifest))
            pin = next.pin
        }
        let closing = try PhoneManifestSteps.correction(last, after: pin, now: now)
        let content = ManifestContent(of: pin)
        try PhoneManifestSteps.require(content == ManifestContent(of: closing), .badCorrection)
        let good = try requireFuture(pin, added: steps.count, closing)
        steps.append(content.step(to: closing))
        let end = try PhoneManifestSteps.accept(closing, last, known: KeyHistory(of: pin), recent: good)
        return PhoneManifestCorrection(
            lastGoodAtMs: good.last?.signedAtMs,
            pinnedFutureMs: known.filter { isFuture($0, closing) }.map(\.signedAtMs),
            steps: steps,
            pendingPin: PendingPhoneManifestPin(pin: end.pin))
    }

    /// The last manifests must be future-dated, all new ones among them, and the one before not after the correction.
    private static func requireFuture(_ pin: PhoneManifestPin, added: Int, _ closing: PhoneManifest) throws -> [ManifestTime] {
        let good = pin.recent.filter { !isFuture($0, closing) }
        let future = pin.recent.count - good.count
        try PhoneManifestSteps.require(future <= maxRun, .runTooLong)
        let notBefore = good.last?.signedAtMs ?? closing.signedAtMs
        try PhoneManifestSteps.require(future >= max(1, added) && closing.signedAtMs >= notBefore, .badCorrection)
        return good
    }

    /// Both times are at least 1, so the subtraction cannot overflow.
    private static func isFuture(_ time: ManifestTime, _ closing: PhoneManifest) -> Bool {
        time.signedAtMs - closing.signedAtMs > leadMs
    }
}
