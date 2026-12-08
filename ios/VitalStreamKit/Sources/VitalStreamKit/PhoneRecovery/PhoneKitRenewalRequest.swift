import Foundation

/// `POST /sync/v1/phone-manifest/kit`: the signed change 4, the new epoch's key seals and the new recovery seal.
struct PhoneKitRenewalRequest: Encodable, Sendable {
    let manifest: Data
    let seals: [PhoneMoveSeal]
    let recovery: PhoneMoveRecovery
    /// The owner's proof of the current code over the change 4, when they still have the kit; nil makes it wait 24 hours.
    let proof: Data?
}
