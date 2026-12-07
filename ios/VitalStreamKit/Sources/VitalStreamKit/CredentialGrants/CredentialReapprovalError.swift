import Foundation

/// Why the phone cannot re-approve a key now.
public enum CredentialReapprovalError: Error, Equatable, Sendable {
    /// The phone's slot holds no manifest the server confirmed: the account's keys are not this phone's.
    case notPhoneKeys
    /// A group the key needs is not in the phone's newest manifest.
    case groupNotListed
    /// The newest manifest lists as many grants as it can hold.
    case tooManyGrants
}
