import Foundation

/// The client for one server's JSON endpoints. Each instance uses its own ephemeral session (`APISession`), stays on
/// the server's origin and under its base path when redirected (`SameOriginRedirects`), and reports a 401 through
/// `onUnauthorized` before throwing `APIError.unauthorized`.
public struct APIClient: Sendable {
    public let baseURL: URL
    public var authorizer: any RequestAuthorizing
    public var session: URLSession
    public var onUnauthorized: @Sendable () async -> Void
    /// Read for every request: whether it may go over mobile data, a hotspot or Low Data Mode.
    public var allowsMobileData: @Sendable () -> Bool

    public init(
        baseURL: URL,
        authorizer: any RequestAuthorizing = AnonymousAuthorizer(),
        session: URLSession = APISession.make(),
        onUnauthorized: @escaping @Sendable () async -> Void = {},
        allowsMobileData: @escaping @Sendable () -> Bool = { true }
    ) {
        self.baseURL = baseURL
        self.authorizer = authorizer
        self.session = session
        self.onUnauthorized = onUnauthorized
        self.allowsMobileData = allowsMobileData
    }

    public func get<Response: Decodable>(_ path: String, as type: Response.Type = Response.self) async throws -> Response {
        try JSONDecoder().decode(type, from: try await send(path, method: "GET"))
    }

    public func post<Body: Encodable, Response: Decodable>(
        _ path: String, body: Body, as type: Response.Type = Response.self
    ) async throws -> Response {
        let encoded = try JSONEncoder().encode(body)
        return try JSONDecoder().decode(type, from: try await send(path, method: "POST", body: encoded))
    }

    /// The body of a successful answer; any other status throws (see `APIStatus`).
    @discardableResult
    public func send(_ path: String, method: String, body: Data? = nil, headers: [String: String] = [:]) async throws -> Data {
        let (data, answer) = try await response(path, method: method, body: body, headers: headers)
        try await check(answer)
        return data
    }

    /// The answer as it came, whatever its status, for callers that read headers or treat statuses themselves.
    public func response(
        _ path: String, method: String, body: Data? = nil, headers: [String: String] = [:]
    ) async throws -> (Data, HTTPURLResponse) {
        let request = APIRequest.make(
            path, method: method, body: body, headers: headers, base: baseURL, mobileData: allowsMobileData())
        let (data, answer) = try await transfer(try await authorizer.authorize(request), bodySize: body?.count ?? 0)
        guard let http = answer as? HTTPURLResponse else {
            throw APIError.notHTTP
        }
        return (data, http)
    }

    /// Throws the error `http`'s status stands for; a 401 is reported first.
    func check(_ http: HTTPURLResponse) async throws {
        guard let error = APIStatus.error(for: http) else {
            return
        }
        if error == .unauthorized {
            await onUnauthorized()
        }
        throw error
    }

    /// `path`, with an optional `?query`, under `baseURL`.
    public static func url(for path: String, on baseURL: URL) -> URL {
        APIRequest.url(for: path, on: baseURL)
    }

    // One request on the wire, within its own time limit. A request given up on or cancelled is waited for until its
    // transport has ended, so the next request never runs next to it.
    private func transfer(_ request: URLRequest, bodySize: Int) async throws -> (Data, URLResponse) {
        let sent = SyncProgress.report
        sent()
        try Task.checkCancellation()
        let end = TransportEnd()
        let redirects = SameOriginRedirects(base: baseURL, onSent: sent)
        do {
            return try await Deadline.run(within: APISession.limit(forBody: bodySize), error: URLError(.timedOut)) {
                [session] in
                defer { end.reached() }
                return try await session.data(for: request, delegate: redirects)
            }
        } catch {
            await end.wait()
            throw error
        }
    }
}
