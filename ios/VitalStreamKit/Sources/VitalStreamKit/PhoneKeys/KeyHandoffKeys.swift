import CryptoKit
import Foundation

/// The keys a plan carries into the next epoch: the old identity key and every epoch of every group.
struct KeyHandoffKeys: Sendable {
    let identity: Curve25519.Signing.PrivateKey
    let groups: [HandoffGroupKey]
}
