import Foundation

/// What `PhoneRootKeyStore` keeps for an account: RK sealed to this phone's Secure Enclave key, the move's key seals under
/// RK, and the phone's sealing and upload keys sealed under a key derived from RK. Read only by this phone.
struct PhoneKeyFile: Codable, Sendable {
    let keyEpoch: Int64
    let sealedRootKey: Data
    let seals: [PhoneMoveSeal]
    let ownKeys: Data

    /// The key epoch of a stored file; nil when the file is damaged. Such a file opens nothing, so it is kept, not deleted.
    static func keyEpoch(of file: Data) -> Int64? {
        try? JSONDecoder().decode(PhoneKeyFile.self, from: file).keyEpoch
    }
}
