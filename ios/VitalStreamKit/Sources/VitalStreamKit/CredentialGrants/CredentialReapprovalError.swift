import Foundation

/// Why the phone cannot re-approve, or stop, a key now.
public enum CredentialReapprovalError: Error, Equatable, Sendable {
    /// The phone's slot holds no manifest the server confirmed: the account's keys are not this phone's.
    case notPhoneKeys
    /// A group the key needs is not in the phone's newest manifest, or the choice names one the key does not read.
    case groupNotListed
    /// The newest manifest lists as many grants as it can hold.
    case tooManyGrants
    /// The words typed back are not the key's: the key the server lists may not be the client's.
    case wordsDoNotMatch
    /// The server gave no readable expiry for the key.
    case unreadableExpiry
    /// The chosen end is in the past, after the key's own expiry, or more than 366 days away.
    case lifetime
    /// The choice reads more groups, or longer, than the phone's earlier grant, and the owner did not add that.
    case widensWithoutOwner
    /// The phone holds no grant of its own for the key, so there is nothing to stop.
    case notGranted
}
