import Foundation

/// What the owner approves: the groups and the end. `widened` is set only by the separate screen where the owner adds
/// groups, or a later end, beyond the phone's earlier grant for the key.
public struct CredentialGrantChoice: Equatable, Sendable {
    public let groups: [String]
    public let expiresAt: Date
    public let widened: Bool

    public init(groups: [String], expiresAt: Date, widened: Bool = false) {
        (self.groups, self.expiresAt, self.widened) = (groups, expiresAt, widened)
    }
}
