import Foundation

/// What the recovery code opened: the account's newest phone manifest, checked as at first use, its pin, the recovery id
/// the proof names, and the keys of that epoch (the old identity key, every group key, history ones included).
struct RecoveryOpened: Sendable {
    let signed: Data
    let pin: PhoneManifestPin
    let recoveryId: UUID
    let keys: KeyHandoffKeys
}
