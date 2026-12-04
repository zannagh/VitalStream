import Foundation

/// What one manifest of a corrected run changed, for the owner to read before agreeing.
public struct CorrectionStep: Equatable, Sendable {
    public let counter: Int64
    public let signedAtMs: Int64
    public let change: KeyChangeKind
    public let identityChanged: Bool
    public let phoneChanged: Bool
    public let groupsChanged: [String]
    public let grantsAdded: [UUID]
    public let grantsRemoved: [UUID]
}
