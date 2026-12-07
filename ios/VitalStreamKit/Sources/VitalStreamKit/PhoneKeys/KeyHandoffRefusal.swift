import Foundation

/// Why the phone refuses the server's key handoff at the move. Any of them stops the move; the account stays as it was.
enum KeyHandoffRefusal: Error, Equatable {
    /// It does not open with this phone's one-time key for this account, move and last server manifest.
    case unreadable
    /// The payload breaks the layout: a wrong length, groups out of order or twice, an epoch below 1, bytes left over.
    case malformed
    /// The identity key is not the one this phone pinned.
    case identityMismatch
    /// The newest key of a group is not exactly what the last server manifest lists, or a group is extra.
    case groupMismatch
}
