import Foundation

extension AccountLogin {
    /// `POST /auth/apple/app/nonce`, Apple's sheet, `POST /auth/apple/app`. Only an Apple ID already linked to an
    /// account signs in. The nonce is fresh for every attempt.
    public func signInWithApple(_ authorizer: any AppleAuthorizing) async throws {
        struct Nonce: Decodable {
            let nonce: String
            let handle: String
        }
        struct SignIn: Encodable {
            let identityToken: String
            let handle: String
        }
        let (data, started) = try await post("auth/apple/app/nonce")
        // A server without Sign in with Apple has no such route.
        if started.statusCode == 404 || started.statusCode == 405 {
            throw LoginError.signInNotOffered
        }
        guard started.statusCode == 200, let nonce = try? JSONDecoder().decode(Nonce.self, from: data) else {
            throw Self.refusal(started.statusCode, conflict: .signInRefused)
        }
        let token = try await authorizer.identityToken(nonce: nonce.nonce)
        let (_, answer) = try await post("auth/apple/app", body: SignIn(identityToken: token, handle: nonce.handle))
        switch answer.statusCode {
        case 204: return
        case 403: throw LoginError.appleNotLinked
        case 400: throw LoginError.signInRefused
        default: throw Self.refusal(answer.statusCode, conflict: .signInRefused)
        }
    }
}
