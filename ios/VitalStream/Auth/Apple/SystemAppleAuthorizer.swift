import AuthenticationServices
import VitalStreamKit

/// Apple's sign-in sheet, asking for an identity token with the server's nonce and nothing else: no name, no email. The
/// server only needs to know which Apple ID signed in.
@MainActor
final class SystemAppleAuthorizer: AppleAuthorizing {
    private let runner = AuthorizationRunner()

    func identityToken(nonce: String) async throws -> String {
        let request = ASAuthorizationAppleIDProvider().createRequest()
        request.requestedScopes = []
        request.nonce = nonce
        let credential = try await sheet(request)
        guard let token = (credential as? ASAuthorizationAppleIDCredential)?.identityToken.flatMap({ String(data: $0, encoding: .utf8) })
        else {
            throw LoginError.authorizationFailed
        }
        return token
    }

    // The sheet's errors as the sign-in screens know them: the person closing it, or anything else.
    private func sheet(_ request: ASAuthorizationAppleIDRequest) async throws -> any ASAuthorizationCredential {
        do {
            return try await runner.run(request)
        } catch let error as ASAuthorizationError where error.code == .canceled {
            throw LoginError.cancelled
        } catch {
            throw LoginError.authorizationFailed
        }
    }
}
