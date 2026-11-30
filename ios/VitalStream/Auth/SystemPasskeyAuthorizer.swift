import AuthenticationServices
import VitalStreamKit

/// The system's passkey sheet. It works only for a domain the app is associated with (`webcredentials`); otherwise the
/// system fails the request and the app points to the QR code.
@MainActor
final class SystemPasskeyAuthorizer: PasskeyAuthorizing {
    private let runner = AuthorizationRunner()

    func assertion(relyingParty: String, challenge: Data) async throws -> PasskeyAssertion {
        let provider = ASAuthorizationPlatformPublicKeyCredentialProvider(relyingPartyIdentifier: relyingParty)
        let request = provider.createCredentialAssertionRequest(challenge: challenge)
        request.userVerificationPreference = .required
        let credential: any ASAuthorizationCredential
        do {
            credential = try await runner.run(request)
        } catch {
            let canceled = (error as? ASAuthorizationError)?.code == .canceled
            throw canceled ? LoginError.cancelled : LoginError.passkeyUnavailable
        }
        guard let passkey = credential as? ASAuthorizationPlatformPublicKeyCredentialAssertion,
              let authenticatorData = passkey.rawAuthenticatorData,
              let signature = passkey.signature,
              let userHandle = passkey.userID
        else {
            throw LoginError.authorizationFailed
        }
        return PasskeyAssertion(
            credentialId: passkey.credentialID,
            authenticatorData: authenticatorData,
            clientDataJSON: passkey.rawClientDataJSON,
            signature: signature,
            userHandle: userHandle
        )
    }
}
