import Foundation

/// Why the phone stops while it makes new keys. The account stays as it was: nothing is signed or sent.
public enum PhoneMoveRefusal: Error, Equatable, Sendable {
    /// The last group the owner typed is not the recovery code's, or the recovery seal does not open.
    case recoveryNotConfirmed
}
