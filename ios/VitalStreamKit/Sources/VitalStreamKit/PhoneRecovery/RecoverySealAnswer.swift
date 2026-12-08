import Foundation

/// `GET /sync/v1/recovery`, for a recovery device: RK sealed under the recovery code, the newest manifest the server's anchor
/// vouches for, and that key epoch's keys sealed under RK. Nothing in it is trusted until the code opens it
/// (`RecoveryOpening`).
struct RecoverySealAnswer: Decodable, Sendable {
    let recoveryId: UUID
    let keyEpoch: Int64
    let identityPublicKey: Data
    let sealed: Data
    let manifest: Data
    let seals: [PhoneMoveSeal]
}
