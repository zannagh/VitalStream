import CryptoKit
import Foundation

/// The server's keys after the phone opened and checked the handoff: the old identity key and every epoch of every group.
struct KeyHandoffKeys: Sendable {
    let identity: Curve25519.Signing.PrivateKey
    let groups: [HandoffGroupKey]
}
