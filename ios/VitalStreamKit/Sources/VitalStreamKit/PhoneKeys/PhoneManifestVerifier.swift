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
        return PhoneManifestCheck(manifest: manifest, outcome: try outcome(of: signed, after: pin), pin: verified.pin)
    }

    /// Checks the one step from server keys to phone keys. The server held the old identity key, so its signature alone
    /// proves little: the result always needs the owner's confirmation. `oldSigned` is the manifest `oldPin` was made from.
    public static func verifyHandover(_ signed: Data, oldSigned: Data, oldPin: ManifestPin, now: Date) throws -> PhoneManifestCheck {
        let verified = try PhoneManifestSteps.handover(signed, oldSigned: oldSigned, oldPin: oldPin, now: now)
        return PhoneManifestCheck(manifest: verified.manifest, outcome: .needsConfirmation, pin: verified.pin)
    }

    /// What the pinned phone's upload key signs to agree to a routine rotation:
    /// `canon("VS1", "key-cosign", 2, SHA-256(body))`. The body names the account.
    static func coSignMessage(body: Data) throws -> Data {
        try CanonWriter.encode { writer in
            try writer.add(VS1.name)
            try writer.add(VS1.keyCoSignLabel)
            try writer.add(PhoneManifest.version)
            try writer.add(PhoneManifestSteps.hash(body))
        }
    }

    /// A routine rotation is only told to the owner when the pinned phone's upload key co-signed it (the current phone
    /// agrees) and it keeps that phone. Without the co-signature, someone holding the identity key could move the account
    /// to keys of their own, also under the pinned phone's id; a move to another phone could rest on a stolen phone's
    /// agreement. Both need the owner's confirmation, as a change for cause does. A co-signature that does not verify is
    /// refused.
    private static func outcome(of signed: Data, after pin: PhoneManifestPin) throws -> ManifestOutcome {
        let parsed = try SignedPhoneManifest(parsing: signed)
        switch parsed.manifest.change {
        case .none:
            return .accepted
        case .rotation where parsed.coSignature.isEmpty:
            return .needsConfirmation
        case .rotation:
            let message = try coSignMessage(body: parsed.body)
            guard Ed25519Signature.isValid(parsed.coSignature, of: message, publicKey: pin.phone.uploadKey) else {
                throw PhoneManifestRefusal.badCoSignature
            }
            // A move to another phone needs the owner even when the old phone agrees.
            return parsed.manifest.phones.allSatisfy { $0.phoneId == pin.phone.phoneId } ? .identityRotated : .needsConfirmation
        case .genesis, .handover, .rotationForCause, .timeCorrection:
            return .needsConfirmation
        }
    }
}
