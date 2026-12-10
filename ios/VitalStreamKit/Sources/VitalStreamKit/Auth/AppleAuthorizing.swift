/// Gets an Apple identity token for a nonce the server handed out. The app's version shows Apple's sheet; tests stub it.
@MainActor
public protocol AppleAuthorizing: AnyObject, Sendable {
    /// A JWT whose nonce is exactly `nonce` (the server compares it unchanged). Throws `LoginError.cancelled` when the
    /// person closes the sheet.
    func identityToken(nonce: String) async throws -> String
}
