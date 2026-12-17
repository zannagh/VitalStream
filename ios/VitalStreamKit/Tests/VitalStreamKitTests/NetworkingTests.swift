import Foundation
import Testing
@testable import VitalStreamKit

/// Server address parsing, same-origin redirects and the JSON client, against an in-process stub.
struct NetworkingTests {
    @Test(arguments: [
        ("https://health.example", "https://health.example"),
        ("  health.example/ ", "https://health.example"),
        ("HTTPS://Health.Example:8443/vs/", "https://health.example:8443/vs"),
        ("health.example//", "https://health.example"),
        ("health.example:8443/a/b", "https://health.example:8443/a/b"),
    ])
    func normalisesServerAddresses(input: String, expected: String) {
        #expect(ServerURL.parse(input)?.absoluteString == expected)
    }

    @Test(arguments: [
        "", "   ", "http://health.example", "ftp://health.example", "https://user:pw@health.example",
        "https://health.example?x=1", "https://health.example#f", "https://", "two words", "health.example/a b",
        "https://health.example\tx",
    ])
    func refusesUnusableAddresses(input: String) {
        #expect(ServerURL.parse(input) == nil)
    }

    @Test(arguments: [
        ("https://health.example", "https://health.example/b", true),
        ("https://health.example/a", "https://other.example/b", false),
        ("https://health.example/a", "http://health.example/b", false),
        ("https://health.example/a", "https://health.example:8443/b", false),
        ("https://health.example/vs", "https://health.example/vs/sync/v1", true),
        ("https://health.example/vs", "https://health.example/vs", true),
        ("https://health.example/vs", "https://health.example/other/sync/v1", false),
        ("https://health.example/vs", "https://health.example/vs-evil/x", false),
        ("https://health.example/vs", "https://health.example/vs/../other", false),
        ("https://health.example/vs", "https://health.example/vs/%2e%2e/admin", false),
        ("https://health.example/vs", "https://health.example/vs/%2E%2E/admin", false),
        ("https://health.example/vs", "https://health.example/vs/a%2Fb", false),
        ("https://health.example/vs/", "https://health.example/vs/x", true),
        ("https://health.example/vs", "https://health.example", false),
        ("https://HEALTH.example/vs", "HTTPS://health.EXAMPLE/vs/x", true),
        ("https://health.example/vs", "https://health.example/vs/./x/../y", true),
        ("https://health.example/vs", "https://health.example//vs/x", false),
        ("https://health.example/vs", "https://health.example/vs/", true),
        ("https://health.example/", "https://health.example//anything", true),
    ])
    func followsOnlyTheSameOrigin(from: String, to: String, allowed: Bool) {
        #expect(SameOriginRedirects.allows(from: URL(string: from), to: URL(string: to)) == allowed)
    }

    @Test func sendsTheCredentialAsABearerToken() async throws {
        let (session, base) = StubURLProtocol.session { _ in (204, [:], Data()) }
        let client = APIClient(baseURL: base, authorizer: BearerAuthorizer(credential: "synthetic"), session: session)
        try await client.send("sync/v1/phone-manifest", method: "GET")
        let request = try #require(StubURLProtocol.recorded(for: base).first)
        #expect(request.value(forHTTPHeaderField: "Authorization") == "Bearer synthetic")
        #expect(request.url?.path() == "/sync/v1/phone-manifest")
    }

    @Test func everyRequestCarriesTheMobileDataChoice() async throws {
        for allowed in [true, false] {
            let (session, base) = StubURLProtocol.session { _ in (204, [:], Data()) }
            let client = APIClient(baseURL: base, session: session, allowsMobileData: { allowed })
            _ = try await client.response("x", method: "GET")
            let request = try #require(StubURLProtocol.recorded(for: base).first)
            #expect(request.allowsExpensiveNetworkAccess == allowed)
            #expect(request.allowsConstrainedNetworkAccess == allowed)
        }
    }

    @Test func reportsA401AndThrows() async throws {
        let (session, base) = StubURLProtocol.session { _ in (401, [:], Data()) }
        let calls = Locked(0)
        let client = APIClient(baseURL: base, session: session, onUnauthorized: { calls.withLock { $0 += 1 } })
        await #expect(throws: APIError.unauthorized) { try await client.send("x", method: "GET") }
        #expect(calls.withLock { $0 } == 1)
    }

    @Test func passesRetryAfterOnAnOverloadedServer() async throws {
        let (session, base) = StubURLProtocol.session { _ in (503, ["Retry-After": "7"], Data()) }
        let client = APIClient(baseURL: base, session: session)
        await #expect(throws: APIError.retryLater(after: 7)) { try await client.send("x", method: "GET") }
    }

    @Test func a503WithoutRetryAfterIsUnvouched_NotBusy_AndNeedsAttention() async throws {
        let (session, base) = StubURLProtocol.session { _ in (503, [:], Data()) }
        let client = APIClient(baseURL: base, session: session)
        await #expect(throws: APIError.unvouched) { try await client.send("x", method: "GET") }
        let stop = try #require(SyncErrors.stop(for: APIError.unvouched) as? SyncStop)
        #expect(stop == .unvouched)
        #expect(stop.concernsKeys)
        #expect(!stop.isWaiting)
        #expect(stop.resumeDelay(failures: 1, now: Date()) == nil)
        #expect(BatchUploader.delay(after: APIError.unvouched, failures: 0) == nil)
    }

    @Test func otherStatusesDoNotReportUnauthorized() async throws {
        let (session, base) = StubURLProtocol.session { _ in (500, [:], Data()) }
        let calls = Locked(0)
        let client = APIClient(baseURL: base, session: session, onUnauthorized: { calls.withLock { $0 += 1 } })
        await #expect(throws: APIError.status(500)) { try await client.send("x", method: "GET") }
        #expect(calls.withLock { $0 } == 0)
    }

    @Test func aQueryStaysAQuery() throws {
        let base = try #require(URL(string: "https://health.example/vs"))
        let url = APIClient.url(for: "/api/v1/samples?since=1", on: base)
        #expect(url.path() == "/vs/api/v1/samples")
        #expect(url.query() == "since=1")
    }

    @Test(arguments: ["cursor=a b", "x=%zz", "q=100%", "x=1?2"])
    func oddQueriesNeverCrash(query: String) throws {
        let base = try #require(URL(string: "https://health.example"))
        let url = APIClient.url(for: "/a?" + query, on: base)
        #expect(url.host() == "health.example")
        #expect(url.path() == "/a")
    }

    @Test func validQueriesAreKeptAsGiven() throws {
        let base = try #require(URL(string: "https://health.example"))
        #expect(APIClient.url(for: "/a?q=a%20b&x=1", on: base).query() == "q=a%20b&x=1")
        #expect(APIClient.url(for: "/a?x=%zz", on: base).query() == "x=%25zz")
        #expect(QueryText.isEncoded("a=%2F"))
        #expect(!QueryText.isEncoded("a=%2"))
        #expect(!QueryText.isEncoded("a=%"))
        #expect(!QueryText.isEncoded("a b"))
        #expect(QueryText.isEncoded(""))
    }

    @Test(arguments: [
        (200, nil, nil), (204, nil, nil), (299, nil, nil), (401, nil, APIError.unauthorized),
        (429, nil, APIError.retryLater(after: nil)), (429, "30", APIError.retryLater(after: 30)),
        (503, "5", APIError.retryLater(after: 5)), (503, nil, APIError.unvouched), (503, "soon", APIError.retryLater(after: nil)),
        (404, nil, APIError.status(404)), (302, nil, APIError.status(302)),
    ] as [(Int, String?, APIError?)])
    func eachStatusMeansOneThing(status: Int, retryAfter: String?, expected: APIError?) throws {
        let url = try #require(URL(string: "https://health.example"))
        let answer = try #require(HTTPURLResponse(
            url: url, statusCode: status, httpVersion: nil, headerFields: retryAfter.map { ["Retry-After": $0] }))
        #expect(APIStatus.error(for: answer) == expected)
    }

    @Test func aCallersHeaderWinsOverTheDefaults_AndJSONIsAsked() async throws {
        let (session, base) = StubURLProtocol.session { _ in (204, [:], Data()) }
        let client = APIClient(baseURL: base, session: session)
        try await client.send("x", method: "POST", body: Data("{}".utf8), headers: ["content-type": "application/x-synthetic"])
        let request = try #require(StubURLProtocol.recorded(for: base).first)
        #expect(request.value(forHTTPHeaderField: "Content-Type") == "application/x-synthetic")
        #expect(request.value(forHTTPHeaderField: "Accept") == "application/json")
        #expect(request.httpMethod == "POST")
    }

    /// A 302 to another host is not followed: the client sees the 302, and the other host gets no request (so it never
    /// sees the credential).
    @Test func aCrossOriginRedirectIsRefused() async throws {
        let target = "\(UUID().uuidString.lowercased()).test"
        StubURLProtocol.answer(host: target) { _ in (200, [:], Data("{}".utf8)) }
        let (session, base) = StubURLProtocol.session { _ in (302, ["Location": "https://\(target)/steal"], Data()) }
        let client = APIClient(baseURL: base, authorizer: BearerAuthorizer(credential: "synthetic"), session: session)
        await #expect(throws: APIError.status(302)) { try await client.send("sync/v1/phone-manifest", method: "GET") }
        #expect(StubURLProtocol.recorded(host: target).isEmpty)
        #expect(StubURLProtocol.recorded(for: base).count == 1)
    }

    @Test func aRedirectOutsideTheBasePathIsRefused() async throws {
        let (session, root) = StubURLProtocol.session { request in
            request.url?.path() == "/vs/a" ? (302, ["Location": "/other/b"], Data()) : (204, [:], Data())
        }
        let base = root.appending(path: "vs")
        let client = APIClient(baseURL: base, session: session)
        await #expect(throws: APIError.status(302)) { try await client.send("a", method: "GET") }
        #expect(StubURLProtocol.recorded(for: base).count == 1)
    }

    @Test func aRedirectUnderTheBasePathIsFollowed() async throws {
        let (session, root) = StubURLProtocol.session { request in
            request.url?.path() == "/vs/a" ? (302, ["Location": "/vs/b"], Data()) : (204, [:], Data())
        }
        let base = root.appending(path: "vs")
        try await APIClient(baseURL: base, session: session).send("a", method: "GET")
        #expect(StubURLProtocol.recorded(for: base).map { $0.url?.path() } == ["/vs/a", "/vs/b"])
    }

    @Test func theClientsSessionKeepsNoCacheOrCookies() {
        let configuration = APISession.configuration()
        #expect(configuration.urlCache == nil)
        #expect(configuration.httpCookieStorage == nil)
        #expect(configuration.httpShouldSetCookies == false)
        #expect(configuration.httpCookieAcceptPolicy == .never)
        #expect(configuration.urlCredentialStorage == nil)
        #expect(configuration.requestCachePolicy == .reloadIgnoringLocalCacheData)
        #expect(APIClient(baseURL: URL(string: "https://health.example")!).session !== URLSession.shared)
    }
}
