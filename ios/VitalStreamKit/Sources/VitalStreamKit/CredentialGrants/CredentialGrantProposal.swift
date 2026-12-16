import Foundation

/// What the screen offers for a key: the groups and end a new grant has unless the owner adds more (never more, or later,
/// than the phone's earlier grant for the key), what was granted before, and what could be added on the separate screen.
public struct CredentialGrantProposal: Equatable, Sendable {
    public let groups: [String]
    public let expiresAt: Date
    /// The phone's own earlier grant for the key, as its manifest lists it; nil for a first grant after the move.
    public let earlierGroups: [String]?
    public let earlierExpiresAt: Date?
    /// Groups the key reads that the earlier grant did not give.
    public let addableGroups: [String]
    /// The latest end: the key's own expiry, at most 366 days ahead.
    public let latestExpiresAt: Date
    /// Whether the phone's newest manifest lists a grant of its own for the key, which "Stop" would drop.
    public let canStop: Bool
    /// Whether the owner asked to stop the key and the server never applied it (it refused the change, which the phone
    /// then dropped): the key still reads until it is stopped again.
    public let stopNotApplied: Bool

    /// The choice that grants exactly what is proposed.
    public var choice: CredentialGrantChoice {
        CredentialGrantChoice(groups: groups, expiresAt: expiresAt)
    }
}
