import Foundation

/// The body of `POST /sync/v1/phone-move/complete`: the signed change 2, its key seals and the recovery seal.
public struct PhoneMoveCompletion: Encodable, Sendable {
    public let moveId: UUID
    public let manifest: Data
    public let seals: [PhoneMoveSeal]
    public let recovery: PhoneMoveRecovery
}
