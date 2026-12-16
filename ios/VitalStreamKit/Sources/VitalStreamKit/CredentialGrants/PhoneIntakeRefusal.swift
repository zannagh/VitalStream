import Foundation

/// The reasons the phone manifest intake refuses with (`409 {"reason": …}`, PhoneManifestIntake and the shared verifier's
/// PhoneManifestRefusal) after which the same bytes can never be taken. Not here: a freeze (it ends), a manifest signed
/// ahead of the server's clock (taken once the clock catches up), missing seals (taken once the seals are stored, and a
/// seal upload refused on the way, by the device check or a proxy, must not cost the change), and any reason this build
/// does not know.
enum PhoneIntakeRefusal {
    static let final: Set<String> = [
        // PhoneManifestIntake
        "KeyEpoch", "NotThePhone", "Handover",
        // PhoneManifestRefusal
        "Malformed", "UnknownVersion", "Downgrade", "WrongUser", "BadSignature", "BadCrossSignature", "FingerprintMismatch",
        "Rollback", "Gap", "BrokenChain", "GroupRollback", "KeyReuse", "PhoneChanged", "BadCorrection", "RunTooLong",
        "BadCoSignature",
    ]

    static func isFinal(_ refusal: DeviceEndpointRefusal) -> Bool {
        final.contains(refusal.reason)
    }
}
