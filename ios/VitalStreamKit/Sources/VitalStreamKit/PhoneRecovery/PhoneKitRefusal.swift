import Foundation

/// The reasons the new kit endpoint refuses with (`409 {"reason": …}`) after which the same change can never be taken:
/// the manifest intake's final ones (`PhoneIntakeRefusal`) and the kit's own. `code` (the proof does not match the
/// current code), `recovery_waiting` (a recovery waits and goes first), `seals` (the seals do not fit the change),
/// `kit_pending` (another new kit waits) and `Frozen` (the phone keys are frozen) all answer before anything is stored,
/// and the owner has to act (a new code, cancelling the recovery, waiting out the freeze) before a new change is made.
/// Not here: any reason this build does not know.
enum PhoneKitRefusal {
    static let own: Set<String> = ["code", "recovery_waiting", "seals", "kit_pending", "Frozen"]

    static func isFinal(_ refusal: DeviceEndpointRefusal) -> Bool {
        own.contains(refusal.reason) || PhoneIntakeRefusal.isFinal(refusal)
    }
}
