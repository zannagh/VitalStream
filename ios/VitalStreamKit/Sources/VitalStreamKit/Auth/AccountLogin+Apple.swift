import Foundation

extension AccountLogin {
    /// Signs in with an Apple ID already linked to an account: a fresh nonce from the server, Apple's sheet with it, and
    /// the token back to the server. An Apple ID that is not linked signs in nowhere.
    public func signInWithApple(_ authorizer: any AppleAuthorizing) async throws {
        let challenge = try await appleNonce()
        let token = try await authorizer.identityToken(nonce: challenge.nonce)
        try await presentAppleToken(token, handle: challenge.handle)
    }

    private struct AppleChallenge: Decodable {
        let nonce: String
        let handle: String
    }

    private struct AppleToken: Encodable {
        let identityToken: String
        let handle: String
    }

    // `POST /auth/apple/app/nonce`. A server that does not offer Apple sign-in has no such route (404 or 405).
    private func appleNonce() async throws -> AppleChallenge {
        let (data, answer) = try await post("auth/apple/app/nonce")
        if [404, 405].contains(answer.statusCode) {
            throw LoginError.signInNotOffered
        }
        guard answer.statusCode == 200, let challenge = try? JSONDecoder().decode(AppleChallenge.self, from: data) else {
            throw Self.refusal(answer.statusCode, conflict: .signInRefused)
        }
        return challenge
    }

    // `POST /auth/apple/app`: 204 signed in, 403 an Apple ID no account is linked to, 400 a token the server refused.
    private func presentAppleToken(_ token: String, handle: String) async throws {
        let (_, answer) = try await post("auth/apple/app", body: AppleToken(identityToken: token, handle: handle))
        switch answer.statusCode {
        case 204:
            return
        case 403:
            throw LoginError.appleNotLinked
        case 400:
            throw LoginError.signInRefused
        case let status:
            throw Self.refusal(status, conflict: .signInRefused)
        }
    }
}
