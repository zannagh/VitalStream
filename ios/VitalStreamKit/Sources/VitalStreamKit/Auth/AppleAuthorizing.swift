/// Asks the system for an Apple identity token that carries `nonce` exactly as given (the server compares it as it
/// is). The real one shows Apple's sheet; tests use a stub.
@MainActor
public protocol AppleAuthorizing: AnyObject, Sendable {
    /// The identity token (a JWT), or `LoginError.cancelled` when the person closed the sheet.
    func identityToken(nonce: String) async throws -> String
}
