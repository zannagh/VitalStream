import Foundation

/// The phone's short sign-in for passphrase pairing. Signing in only identifies the account: it creates nothing and
/// enrolls nothing. The passphrase then goes to the same unlock endpoint as the web's, and the server answers with a
/// single-use pairing code and ends the session. The phone never holds the root key.
public actor AccountLogin {
    public let server: ServerAddress
    private let client: APIClient
    private var cookies = SessionCookies()

    public init(server: ServerAddress, session: URLSession = APISession.make()) {
        self.server = server
        client = APIClient(baseURL: server.url, session: session)
    }

    /// Ends the session, as far as the server can be reached, and forgets its cookies.
    public func end() async {
        if cookies.header != nil {
            _ = try? await post("auth/logout")
        }
        cookies.clear()
    }

    /// Unlocks the session with the passphrase and asks for a pairing offer, which ends the session.
    public func pairingOffer(passphrase: String, now: Date = Date()) async throws -> PairingOffer {
        struct Unlock: Encodable {
            let passphrase: String
        }
        let (_, unlocked) = try await post("account/unlock", body: Unlock(passphrase: passphrase))
        try Self.checkUnlock(unlocked.statusCode)
        struct Pairing: Encodable {
            let endSession: Bool
        }
        let (data, paired) = try await post("account/devices/pairing", body: Pairing(endSession: true))
        guard paired.statusCode == 200 else {
            throw Self.refusal(paired.statusCode, conflict: .noKeys)
        }
        cookies.clear()
        guard let offer = try? PairingOffer.parse(String(decoding: data, as: UTF8.self), now: now) else {
            throw LoginError.unexpected(200)
        }
        guard offer.server == server else {
            throw LoginError.serverMismatch
        }
        return offer
    }

    private static func checkUnlock(_ status: Int) throws(LoginError) {
        switch status {
        case 204: return
        case 403: throw .wrongPassphrase
        default: throw refusal(status, conflict: .noKeys)
        }
    }

    static func refusal(_ status: Int, conflict: LoginError) -> LoginError {
        switch status {
        case 401: .sessionEnded
        case 409: conflict
        case 429: .rateLimited
        case 503: .busy
        default: .unexpected(status)
        }
    }

    func post(_ path: String, body: (some Encodable)? = String?.none) async throws -> (Data, HTTPURLResponse) {
        var headers = ["Origin": server.origin]
        headers["Cookie"] = cookies.header
        let data = try body.map { try JSONEncoder().encode($0) }
        let answer: (Data, HTTPURLResponse)
        do {
            answer = try await client.response(path, method: "POST", body: data, headers: headers)
        } catch {
            throw LoginError.unreachable
        }
        cookies.take(from: answer.1, url: server.url)
        return answer
    }
}
