import Foundation

/// What is kept from the last accepted manifest. `groups` holds the newest key ever seen for each group, and
/// `usedKeys` the SHA-256 of every public key ever seen. `listed` and `grants` are the last manifest's own lists, and `recent`
/// what it and the latest earlier manifests changed, oldest first: a time correction is checked against them.
public struct PhoneManifestPin: Equatable, Sendable {
    public let userId: UUID
    public let identityKey: Data
    public let keyEpoch: Int64
    public let counter: Int64
    public let signedAtMs: Int64
    public let manifestHash: Data
    public let phone: ManifestPhone
    public let groups: [GroupKeyMark]
    public let listed: [ManifestGroupKey]
    public let grants: [ManifestGrant]
    public let recent: [ManifestStep]
    /// The earliest time a correction may have, if a handover set one.
    public let notBeforeMs: Int64?
    public let usedKeys: Set<Data>
}
