import CryptoKit
import Foundation

/// The keys this phone holds for an account whose keys moved to it, opened after the owner's Face ID: the identity key
/// and the group keys of the newest confirmed manifest (`pin`), for approving a browser or an API key. Kept only for the
/// approval at hand.
struct PhoneHeldKeys: BrowserApprovalKeys {
    let pin: PhoneManifestPin
    private let identity: Curve25519.Signing.PrivateKey
    private let groups: [String: Curve25519.KeyAgreement.PrivateKey]

    init(pin: PhoneManifestPin, identity: Curve25519.Signing.PrivateKey, groups: [String: Curve25519.KeyAgreement.PrivateKey]) {
        (self.pin, self.identity, self.groups) = (pin, identity, groups)
    }

    var accountId: UUID { pin.userId }

    var keyEpoch: Int64 { pin.keyEpoch }

    var listed: [ManifestGroupKey] { pin.listed }

    func groupKey(_ group: String, epoch: Int64) throws -> Curve25519.KeyAgreement.PrivateKey {
        guard let key = groups["\(group)/\(epoch)"] else {
            throw VS1Error.unacceptableKey
        }
        return key
    }

    func identityKey() throws -> Curve25519.Signing.PrivateKey {
        identity
    }
}
