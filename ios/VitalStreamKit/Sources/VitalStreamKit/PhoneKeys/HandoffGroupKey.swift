import CryptoKit
import Foundation

/// One group key of one epoch from the server's key handoff.
struct HandoffGroupKey: Sendable {
    let group: String
    let groupEpoch: Int64
    let privateKey: Curve25519.KeyAgreement.PrivateKey
}
