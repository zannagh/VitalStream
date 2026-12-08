import Foundation

/// Where a recovery on this phone stands; one screen each.
public enum PhoneRecoveryStage: Equatable, Sendable {
    /// Nothing sent yet (or the last attempt was cancelled): the owner enters the kit.
    case enterKit
    /// The change 4 is signed and sent; the server carries it out 24 hours after the request unless it is cancelled.
    case waiting
    /// The server carried it out: this iPhone holds the account's keys.
    case done
}
