import CryptoKit
import Foundation

/// One group key of one epoch that a plan carries into the next epoch.
struct HandoffGroupKey: Sendable {
    let group: String
    let groupEpoch: Int64
    let privateKey: Curve25519.KeyAgreement.PrivateKey
}
