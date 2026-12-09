import Foundation

/// What the phone itself knows of its write grants when it checks a write on an account whose phone holds the keys: its
/// identity key, key epoch and the grants its newest manifest lists. Never taken from an item.
public struct PhoneWriteTrust: Equatable, Sendable {
    public let identityKey: Data
    public let keyEpoch: Int64
    public let grants: [ManifestGrant]

    public init(identityKey: Data, keyEpoch: Int64, grants: [ManifestGrant]) {
        (self.identityKey, self.keyEpoch, self.grants) = (identityKey, keyEpoch, grants)
    }

    /// From the phone's newest manifest.
    public init(pin: PhoneManifestPin) {
        self.init(identityKey: pin.identityKey, keyEpoch: pin.keyEpoch, grants: pin.grants)
    }
}
