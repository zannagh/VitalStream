import Foundation

/// `POST /sync/v1/handoff/change`: the handoff, the co-signed change 3, the owner's phone-change proof, the new seals and
/// the new recovery seal.
struct PhoneHandoffChange: Encodable, Sendable {
    let handoffId: UUID
    let manifest: Data
    let proof: Data
    let seals: [PhoneMoveSeal]
    let recovery: PhoneMoveRecovery
}
