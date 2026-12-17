import Foundation

/// The reasons the grant upload refuses with (`409 {"reason": …}`, CredentialGrantIntake) after which the same grant can
/// never be taken. Not here: `no_manifest` and `not_listed` (taken once the manifest that lists the grant is stored),
/// `clock_ahead` (taken once the server's clock catches up), `credential` (the key's standing can change), and any reason
/// this build does not know. A 409 without a reason is the device middleware's, and no 400, 403 or 5xx says the intake
/// judged the grant either: all of those leave the grant waiting.
enum CredentialGrantRefusal {
    static let final: Set<String> = [
        "unknown_credential", "stopped", "id_taken", "wraps", "access", "other_credential", "key_epoch", "group_epoch",
        "groups", "lifetime", "malformed", "unknown_version", "other_account", "bad_signature", "bad_lifetime", "expired",
    ]

    static func isFinal(_ refusal: DeviceEndpointRefusal) -> Bool {
        final.contains(refusal.reason)
    }
}
