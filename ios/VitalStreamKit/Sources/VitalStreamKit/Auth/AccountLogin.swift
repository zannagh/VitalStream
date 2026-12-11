import Foundation

/// The phone's short sign-in, to make this app an account's recovery device. Signing in only identifies the account: it
/// creates nothing and enrolls nothing. Pairing itself is by QR code only.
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
