import Foundation

/// Answers requests from canned handlers, one per host, so tests running side by side don't see each other's answers.
/// Every request is recorded. Nothing leaves the process.
final class StubURLProtocol: URLProtocol {
    typealias Handler = @Sendable (URLRequest) -> (Int, [String: String], Data)

    private static let handlers = Locked<[String: Handler]>([:])
    private static let requests = Locked<[String: [URLRequest]]>([:])

    /// A session whose requests to a fresh host are answered by `handler`; returns the base URL.
    static func session(_ handler: @escaping Handler) -> (URLSession, URL) {
        let host = "\(UUID().uuidString.lowercased()).test"
        handlers.withLock { $0[host] = handler }
        let configuration = URLSessionConfiguration.ephemeral
        configuration.protocolClasses = [StubURLProtocol.self]
        return (URLSession(configuration: configuration), URL(string: "https://\(host)")!)
    }

    static func recorded(for base: URL) -> [URLRequest] {
        requests.withLock { $0[base.host() ?? ""] ?? [] }
    }

    override class func canInit(with request: URLRequest) -> Bool {
        true
    }

    override class func canonicalRequest(for request: URLRequest) -> URLRequest {
        request
    }

    override func startLoading() {
        let host = request.url?.host() ?? ""
        Self.requests.withLock { $0[host, default: []].append(request) }
        let handler = Self.handlers.withLock { $0[host] }
        let (status, headers, data) = handler?(request) ?? (404, [:], Data())
        let response = HTTPURLResponse(url: request.url!, statusCode: status, httpVersion: nil, headerFields: headers)!
        client?.urlProtocol(self, didReceive: response, cacheStoragePolicy: .notAllowed)
        client?.urlProtocol(self, didLoad: data)
        client?.urlProtocolDidFinishLoading(self)
    }

    override func stopLoading() {}
}
