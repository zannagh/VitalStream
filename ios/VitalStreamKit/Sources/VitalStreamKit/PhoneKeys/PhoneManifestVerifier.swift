import Foundation

/// Checks a phone-signed manifest. Each one must follow directly from the pinned one: next counter, hash of the one
/// before, same identity key or a change the old key signed. The old format is never accepted here, and neither is a time
/// correction, which `PhoneManifestCorrections` checks.
public enum PhoneManifestVerifier {
    /// How far the signing time may run ahead of the clock.
    public static let maxClockLead: TimeInterval = 86_400

    public static func verifyFirstUse(_ signed: Data, _ firstUse: PhoneManifestFirstUse, now: Date) throws -> PhoneManifestCheck {
        let verified = try PhoneManifestSteps.firstUse(signed, firstUse, now: now)
        return PhoneManifestCheck(manifest: verified.manifest, outcome: .accepted, pin: verified.pin)
    }

    public static func verify(_ signed: Data, against pin: PhoneManifestPin, now: Date) throws -> PhoneManifestCheck {
        let manifest = try PhoneManifestSteps.verifySignatures(signed, userId: pin.userId, now: now)
        if ConstantTime.equals(PhoneManifestSteps.hash(signed), pin.manifestHash) {
            return PhoneManifestCheck(manifest: manifest, outcome: .accepted, pin: pin)
        }
        let verified = try PhoneManifestSteps.next(signed, after: pin, now: now)
        return PhoneManifestCheck(manifest: manifest, outcome: outcome(of: manifest.change), pin: verified.pin)
    }

    /// Checks the one step from server keys to phone keys. The server held the old identity key, so its signature alone
    /// proves little: the result always needs the owner's confirmation. `oldSigned` is the manifest `oldPin` was made from.
    public static func verifyHandover(_ signed: Data, oldSigned: Data, oldPin: ManifestPin, now: Date) throws -> PhoneManifestCheck {
        let verified = try PhoneManifestSteps.handover(signed, oldSigned: oldSigned, oldPin: oldPin, now: now)
        return PhoneManifestCheck(manifest: verified.manifest, outcome: .needsConfirmation, pin: verified.pin)
    }

    private static func outcome(of change: KeyChangeKind) -> ManifestOutcome {
        switch change {
        case .none: .accepted
        case .rotation: .identityRotated
        case .genesis, .handover, .rotationForCause, .timeCorrection: .needsConfirmation
        }
    }
}
