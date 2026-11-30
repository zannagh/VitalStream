import AuthenticationServices
import VitalStreamKit

/// Apple's sheet: asks for an identity token carrying the server's nonce. No name or email: the server only needs to
/// know which Apple ID signed.
@MainActor
final class SystemAppleAuthorizer: AppleAuthorizing {
    private let runner = AuthorizationRunner()

    func identityToken(nonce: String) async throws -> String {
        let request = ASAuthorizationAppleIDProvider().createRequest()
        request.requestedScopes = []
        request.nonce = nonce
        let credential: any ASAuthorizationCredential
        do {
            credential = try await runner.run(request)
        } catch {
            let canceled = (error as? ASAuthorizationError)?.code == .canceled
            throw canceled ? LoginError.cancelled : LoginError.authorizationFailed
        }
        guard let data = (credential as? ASAuthorizationAppleIDCredential)?.identityToken,
              let token = String(data: data, encoding: .utf8)
        else {
            throw LoginError.authorizationFailed
        }
        return token
    }
}
