import Foundation

/// Signs a WebAuthn challenge with one of the person's passkeys for the relying party `relyingParty`.
@MainActor
public protocol PasskeyAuthorizing: AnyObject, Sendable {
    /// Throws `LoginError.cancelled` or `LoginError.passkeyUnavailable`.
    func assertion(relyingParty: String, challenge: Data) async throws -> PasskeyAssertion
}
