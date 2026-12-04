import Foundation

/// What one accepted manifest changed from the one before. A pin keeps these of its last manifests, so the owner of a
/// device that already accepted future-dated manifests is shown the same changes as everyone else.
public struct ManifestStep: Equatable, Sendable {
    public let counter: Int64
    public let signedAtMs: Int64
    public let change: KeyChangeKind
    public let identityChanged: Bool
    public let phoneChanged: Bool
    public let groupsChanged: [String]
    public let grantsAdded: [UUID]
    public let grantsRemoved: [UUID]
}
