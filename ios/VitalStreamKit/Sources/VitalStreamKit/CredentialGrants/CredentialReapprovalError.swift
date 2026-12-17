import Foundation

/// Why the phone cannot re-approve, or stop, a key now.
public enum CredentialReapprovalError: Error, Equatable, Sendable {
    /// The phone's slot holds no manifest the server confirmed: the account's keys are not this phone's.
    case notPhoneKeys
    /// A new recovery kit waits its 24 hours: nothing else is signed until it is carried out or cancelled.
    case newKitWaiting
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
    /// The server's copy of the key's grant is not the one this phone signed and the server took.
    case serverDisagrees
    /// The server refused the grant for good (409 with a final reason); the phone drops it and does not send it again.
    case refusedByServer(Int)
}
