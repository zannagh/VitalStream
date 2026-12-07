import Foundation

/// The owner typed back the words the phone asked for, and they are the listed key's: only `CredentialWordsCheck` makes
/// this, and approving needs it.
public struct ConfirmedWords: Sendable {
    let credentialId: UUID
    let publicKey: Data
}
