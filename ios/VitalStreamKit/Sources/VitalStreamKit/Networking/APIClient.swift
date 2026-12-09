import Foundation

/// Calls one server's JSON endpoints over its own ephemeral session (no cache, no cookies; see `APISession`). Redirects
/// stay on the same origin and under the base path. A 401 means the credential no longer works: the client reports it
/// through `onUnauthorized` and throws.
public struct APIClient: Sendable {
    public let baseURL: URL
    public var authorizer: any RequestAuthorizing
    public var session: URLSession
    public var onUnauthorized: @Sendable () async -> Void
    /// Asked for every request: whether it may use mobile data, a hotspot or Low Data Mode.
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
        try JSONDecoder().decode(Response.self, from: try await send(path, method: "GET"))
    }

    public func post<Body: Encodable, Response: Decodable>(
        _ path: String,
        body: Body,
        as type: Response.Type = Response.self
    ) async throws -> Response {
        let data = try await send(path, method: "POST", body: try JSONEncoder().encode(body))
        return try JSONDecoder().decode(Response.self, from: data)
    }

    @discardableResult
    public func send(
        _ path: String,
        method: String,
        body: Data? = nil,
        headers: [String: String] = [:]
    ) async throws -> Data {
        let (data, http) = try await response(path, method: method, body: body, headers: headers)
        try await check(http)
        return data
    }

    /// The answer whatever its status, for callers that read headers or give statuses their own meaning.
    public func response(
        _ path: String,
        method: String,
        body: Data? = nil,
        headers: [String: String] = [:]
    ) async throws -> (Data, HTTPURLResponse) {
        var request = URLRequest(url: Self.url(for: path, on: baseURL))
        request.httpMethod = method
        let mobile = allowsMobileData()
        request.allowsExpensiveNetworkAccess = mobile
        request.allowsConstrainedNetworkAccess = mobile
        request.setValue("application/json", forHTTPHeaderField: "Accept")
        if let body {
            request.httpBody = body
            request.setValue("application/json", forHTTPHeaderField: "Content-Type")
        }
        for (name, value) in headers {
            request.setValue(value, forHTTPHeaderField: name)
        }
        // The per-task delegate decides every redirect of this request (see `SameOriginRedirects`).
        let authorized = try await authorizer.authorize(request)
        let progress = SyncProgress.report
        progress()
        try Task.checkCancellation()
        let end = TransportEnd()
        let data: Data
        let response: URLResponse
        do {
            (data, response) = try await Deadline.run(
                within: APISession.limit(forBody: body?.count ?? 0), error: URLError(.timedOut)
            ) { [session, baseURL] in
                defer { end.reached() }
                return try await session.data(
                    for: authorized, delegate: SameOriginRedirects(base: baseURL, onSent: progress))
            }
        } catch {
            // Given up on, or cancelled: the next request waits until this one is off the line.
            await end.wait()
            throw error
        }
        guard let http = response as? HTTPURLResponse else {
            throw APIError.notHTTP
        }
        return (data, http)
    }

    func check(_ http: HTTPURLResponse) async throws {
        switch http.statusCode {
        case 200..<300:
            return
        case 401:
            await onUnauthorized()
            throw APIError.unauthorized
        case 503 where http.value(forHTTPHeaderField: "Retry-After") == nil:
            // A busy server always says when to come back; one that does not cannot vouch for the keys.
            throw APIError.unvouched
        case 429, 503:
            throw APIError.retryLater(after: http.value(forHTTPHeaderField: "Retry-After").flatMap { Int($0) })
        default:
            throw APIError.status(http.statusCode)
        }
    }

    /// `path` with an optional `?query`: the path is appended to the base and the query is kept as a query.
    public static func url(for path: String, on baseURL: URL) -> URL {
        let split = path.firstIndex(of: "?")
        let pathPart = split.map { String(path[..<$0]) } ?? path
        let query = split.map { String(path[path.index(after: $0)...]) }
        let url = baseURL.appending(path: pathPart)
        guard let query, !query.isEmpty,
              var components = URLComponents(url: url, resolvingAgainstBaseURL: false)
        else {
            return url
        }
        // Foundation aborts on a query that is not valid percent-encoding, so such a query (a space, a stray `%`) is
        // encoded first; a valid one is kept exactly as given.
        components.percentEncodedQuery = isPercentEncoded(query)
            ? query
            : query.addingPercentEncoding(withAllowedCharacters: .urlQueryAllowed)
        return components.url ?? url
    }

    /// Whether every character is allowed in a query and every `%` starts a two-digit hex escape.
    static func isPercentEncoded(_ query: String) -> Bool {
        let scalars = Array(query.unicodeScalars)
        var index = 0
        while index < scalars.count {
            let scalar = scalars[index]
            if scalar == "%" {
                guard index + 2 < scalars.count, scalars[index + 1].properties.isASCIIHexDigit,
                      scalars[index + 2].properties.isASCIIHexDigit
                else {
                    return false
                }
                index += 3
                continue
            }
            guard CharacterSet.urlQueryAllowed.contains(scalar) else {
                return false
            }
            index += 1
        }
        return true
    }
}
