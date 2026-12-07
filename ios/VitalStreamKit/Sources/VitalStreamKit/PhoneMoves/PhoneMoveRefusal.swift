import Foundation

/// Why the phone stops a move. The account stays as it was: nothing is signed or sent.
public enum PhoneMoveRefusal: Error, Equatable, Sendable {
    /// A record of this group and epoch does not open with the handed-over keys.
    case testReadFailed(group: String, groupEpoch: Int64)
    /// The last group the owner typed is not the recovery code's, or the recovery seal does not open.
    case recoveryNotConfirmed
}
