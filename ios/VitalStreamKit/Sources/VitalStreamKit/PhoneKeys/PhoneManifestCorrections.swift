import Foundation

/// Checks a run of future-dated manifests that ends with a time correction. Nothing of it is accepted before the closing
/// correction is valid and the owner agreed. "Future" means more than a day after the correction's own time, so a device
/// whose clock is wrong decides the same as every other one.
public enum PhoneManifestCorrections {
    /// How many future-dated manifests one correction may repair.
    public static let maxRun = 16
    static let leadMs = Int64(PhoneManifestVerifier.maxClockLead * 1000)

    /// Checks a run that follows from the pinned manifest, which may itself be future-dated.
    public static func verify(_ run: [Data], against pin: PhoneManifestPin, now: Date) throws -> PhoneManifestCorrection {
        try requireShape(run, minimum: 1)
        return try finish(run[...], pin, floorMs: nil, now: now)
    }

    /// Checks a run that starts with the handover from server keys. The correction may not be dated more than a day before
    /// the old manifest's counter, which follows the server's clock in milliseconds and may lead it by a day.
    public static func verifyHandover(_ run: [Data], oldSigned: Data, oldPin: ManifestPin, now: Date) throws -> PhoneManifestCorrection {
        try requireShape(run, minimum: 2)
        let first = try PhoneManifestSteps.handover(run[0], oldSigned: oldSigned, oldPin: oldPin, now: nil)
        return try finish(run.dropFirst(), first.pin, floorMs: oldPin.counter - leadMs, now: now)
    }

    /// Checks a run that starts with the first manifest this device sees, which is never a correction.
    public static func verifyFirstUse(_ run: [Data], _ firstUse: PhoneManifestFirstUse, now: Date) throws -> PhoneManifestCorrection {
        try requireShape(run, minimum: 2)
        let first = try PhoneManifestSteps.firstUse(run[0], firstUse, now: nil)
        return try finish(run.dropFirst(), first.pin, floorMs: nil, now: now)
    }

    private static func requireShape(_ run: [Data], minimum: Int) throws {
        try PhoneManifestSteps.require(run.count <= maxRun + 1, .runTooLong)
        guard run.count >= minimum, let last = run.last else {
            throw PhoneManifestRefusal.badCorrection
        }
        try PhoneManifestSteps.require(try SignedPhoneManifest(parsing: last).manifest.change == .timeCorrection, .badCorrection)
    }

    /// Takes the rest of the run, then checks the closing correction.
    private static func finish(_ rest: ArraySlice<Data>, _ start: PhoneManifestPin, floorMs: Int64?, now: Date) throws
        -> PhoneManifestCorrection {
        guard let last = rest.last else {
            throw PhoneManifestRefusal.badCorrection
        }
        var pin = start
        for signed in rest.dropLast() {
            pin = try PhoneManifestSteps.next(signed, after: pin, now: nil).pin
        }
        let closing = try PhoneManifestSteps.correction(last, after: pin, now: now)
        let content = ManifestContent(of: pin)
        try PhoneManifestSteps.require(content == ManifestContent(of: closing), .badCorrection)
        let (good, future) = try split(pin, added: rest.count - 1, closing, floorMs: floorMs)
        let end = try PhoneManifestSteps.accept(closing, last, known: KeyHistory(of: pin), recent: good, before: content)
        return PhoneManifestCorrection(
            lastGoodAtMs: good.last?.signedAtMs,
            steps: future + [content.step(to: closing)],
            pendingPin: PendingPhoneManifestPin(pin: end.pin))
    }

    /// Splits the known steps into good and future-dated ones. Every new manifest must be future-dated, and at most
    /// `maxRun` may be. Only manifests after the last good one and the last correction may be re-dated, and the correction
    /// is not dated before either.
    private static func split(_ pin: PhoneManifestPin, added: Int, _ closing: PhoneManifest, floorMs: Int64?) throws
        -> (good: [ManifestStep], future: [ManifestStep]) {
        let good = pin.recent.filter { !isFuture($0, closing) }
        let future = pin.recent.filter { isFuture($0, closing) }
        try PhoneManifestSteps.require(future.count <= maxRun, .runTooLong)
        let notBefore = max(good.last?.signedAtMs ?? .min, floorMs ?? .min)
        try PhoneManifestSteps.require(
            future.count >= max(1, added)
                && pin.recent.dropFirst(good.count).allSatisfy { isFuture($0, closing) && $0.change != .timeCorrection }
                && closing.signedAtMs >= notBefore,
            .badCorrection)
        return (good, future)
    }

    /// Both times are at least 1, so the subtraction cannot overflow.
    static func isFuture(_ step: ManifestStep, _ closing: PhoneManifest) -> Bool {
        step.signedAtMs - closing.signedAtMs > leadMs
    }
}
