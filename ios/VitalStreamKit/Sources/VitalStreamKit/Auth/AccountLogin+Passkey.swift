import Foundation

extension AccountLogin {
    private struct Started: Decodable {
        struct Options: Decodable {
            let challenge: String
            let rpId: String
        }

        let ceremony: String
        let options: Options
    }

    /// `POST /auth/login/start`, the system's passkey sheet, `POST /auth/login`.
    public func signInWithPasskey(_ authorizer: any PasskeyAuthorizing) async throws {
        let (data, started) = try await post("auth/login/start")
        guard started.statusCode == 200, let answer = try? JSONDecoder().decode(Started.self, from: data),
              let challenge = Base64URL.decode(answer.options.challenge)
        else {
            throw Self.refusal(started.statusCode, conflict: .signInRefused)
        }
        // The server's relying party is its own host name; a server cannot ask for a passkey of another site.
        guard answer.options.rpId.lowercased() == server.host else {
            throw LoginError.serverMismatch
        }
        let assertion = try await authorizer.assertion(relyingParty: server.host, challenge: challenge)
        let finish = PasskeyFinish(ceremony: answer.ceremony, assertion: assertion)
        let (_, finished) = try await post("auth/login", body: finish)
        switch finished.statusCode {
        case 204: return
        case 400: throw LoginError.signInRefused
        default: throw Self.refusal(finished.statusCode, conflict: .signInRefused)
        }
    }
}
