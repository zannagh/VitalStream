import Foundation

/// What is kept from the last accepted manifest. `groups` holds the newest key ever seen for each group, also of groups
/// the last manifest no longer lists, so a group cannot come back with an older key.
public struct PhoneManifestPin: Equatable, Sendable {
    public let userId: UUID
    public let identityKey: Data
    public let keyEpoch: Int64
    public let counter: Int64
    public let signedAtMs: Int64
    public let manifestHash: Data
    public let groups: [ManifestGroupKey]
}
