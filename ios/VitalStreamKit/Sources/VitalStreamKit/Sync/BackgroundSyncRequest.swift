import Foundation

/// A background task to ask the system for. iOS decides when it really runs.
public struct BackgroundSyncRequest: Equatable, Sendable {
    public let kind: BackgroundSyncKind
    public let earliest: Date
    public let requiresNetwork: Bool
    public let requiresPower: Bool
}
