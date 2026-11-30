import Foundation
@testable import VitalStreamKit

/// Answers requests from canned handlers, one per host, so tests running side by side don't see each other's answers.
/// Every request is recorded per host. A 3xx answer with a `Location` header is handed to URLSession as a redirect, so
/// the task's delegate decides whether it is followed. Nothing leaves the process.
final class StubURLProtocol: URLProtocol {
    typealias Handler = @Sendable (URLRequest) -> (Int, [String: String], Data)

    private static let handlers = Locked<[String: Handler]>([:])
    private static let requests = Locked<[String: [URLRequest]]>([:])

    /// A fresh host answered by `handler`, and a session built like the client's own (`APISession`).
    static func session(_ handler: @escaping Handler) -> (URLSession, URL) {
        let host = "\(UUID().uuidString.lowercased()).test"
        answer(host: host, with: handler)
        let configuration = APISession.configuration()
        configuration.protocolClasses = [StubURLProtocol.self]
        return (URLSession(configuration: configuration), URL(string: "https://\(host)")!)
    }

    /// Registers `handler` for another host, for redirect targets.
    static func answer(host: String, with handler: @escaping Handler) {
        handlers.withLock { $0[host] = handler }
    }

    static func recorded(host: String) -> [URLRequest] {
        requests.withLock { $0[host] ?? [] }
    }

    static func recorded(for base: URL) -> [URLRequest] {
        recorded(host: base.host() ?? "")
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
        guard let url = request.url,
              let response = HTTPURLResponse(url: url, statusCode: status, httpVersion: nil, headerFields: headers)
        else {
            client?.urlProtocol(self, didFailWithError: URLError(.badURL))
            return
        }
        if (300..<400).contains(status), let location = headers["Location"],
           let target = URL(string: location, relativeTo: url)?.absoluteURL {
            // If the delegate follows it, URLSession stops this load and ignores what follows; if it refuses, the
            // redirect response below is the task's answer.
            client?.urlProtocol(self, wasRedirectedTo: URLRequest(url: target), redirectResponse: response)
        }
        client?.urlProtocol(self, didReceive: response, cacheStoragePolicy: .notAllowed)
        client?.urlProtocol(self, didLoad: data)
        client?.urlProtocolDidFinishLoading(self)
    }

    override func stopLoading() {}
}
