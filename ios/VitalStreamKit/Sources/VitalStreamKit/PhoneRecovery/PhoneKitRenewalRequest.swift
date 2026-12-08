import Foundation

/// `POST /sync/v1/phone-manifest/kit`: the signed change 4, the new epoch's key seals and the new recovery seal.
struct PhoneKitRenewalRequest: Encodable, Sendable {
    let manifest: Data
    let seals: [PhoneMoveSeal]
    let recovery: PhoneMoveRecovery
}
