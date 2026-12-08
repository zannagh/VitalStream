import Foundation

/// `POST /sync/v1/recovery`: the signed change 4, the proof that this phone holds the code (never the code), the new
/// key seals and the new recovery seal with its verifier.
struct PhoneRecoveryRequest: Encodable, Sendable {
    let manifest: Data
    let proof: Data
    let seals: [PhoneMoveSeal]
    let recovery: PhoneMoveRecovery
}
