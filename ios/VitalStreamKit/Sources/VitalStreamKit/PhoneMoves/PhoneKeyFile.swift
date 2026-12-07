import Foundation

/// What `PhoneRootKeyStore` keeps for an account: RK sealed to this phone's Secure Enclave key, the move's key seals under
/// RK, and the phone's sealing and upload keys sealed under a key derived from RK. Read only by this phone.
struct PhoneKeyFile: Codable, Sendable {
    let keyEpoch: Int64
    let sealedRootKey: Data
    let seals: [PhoneMoveSeal]
    let ownKeys: Data
}
