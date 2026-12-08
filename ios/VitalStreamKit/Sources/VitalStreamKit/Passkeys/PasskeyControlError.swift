import Foundation

/// Why the phone could not remove a passkey.
public enum PasskeyControlError: Error, Equatable, Sendable {
    /// The account's last passkey: the owner adds another one on the web first.
    case lastOne
    /// This phone is not the account's phone, or the server holds the keys.
    case notThePhone
    /// The passkey is gone already.
    case notFound
}
