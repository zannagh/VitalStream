import Foundation
@testable import VitalStreamKit

/// An in-process server for tests. Each test gets its own made-up host with its own handler, so tests running at the
/// same time never answer each other, and every request a host gets is kept for the test to look at. A 3xx with a
/// `Location` is passed to URLSession as a redirect, so the request's delegate decides whether it is followed. Nothing
/// goes over the network.
final class StubURLProtocol: URLProtocol {
    typealias Handler = @Sendable (URLRequest) -> (Int, [String: String], Data)

    private struct Host {
        var handler: Handler?
        var seen: [URLRequest] = []
    }

    private static let hosts = Locked<[String: Host]>([:])

    /// A new host answered by `handler`, and a session configured as the client's own but loading through this stub.
    static func session(_ handler: @escaping Handler) -> (URLSession, URL) {
        let name = UUID().uuidString.lowercased() + ".test"
        answer(host: name, with: handler)
        let configuration = APISession.configuration()
        configuration.protocolClasses = [Self.self]
        return (URLSession(configuration: configuration), URL(string: "https://" + name)!)
    }

    /// Answers `host` with `handler` too, for a redirect's target.
    static func answer(host: String, with handler: @escaping Handler) {
        hosts.withLock { $0[host, default: Host()].handler = handler }
    }

    static func recorded(host: String) -> [URLRequest] {
        hosts.withLock { $0[host]?.seen ?? [] }
    }

    static func recorded(for base: URL) -> [URLRequest] {
        recorded(host: base.host() ?? "")
    }

    override class func canInit(with request: URLRequest) -> Bool { true }

    override class func canonicalRequest(for request: URLRequest) -> URLRequest { request }

    override func startLoading() {
        guard let url = request.url else {
            client?.urlProtocol(self, didFailWithError: URLError(.badURL))
            return
        }
        let name = url.host() ?? ""
        let handler = Self.hosts.withLock { hosts -> Handler? in
            hosts[name, default: Host()].seen.append(request)
            return hosts[name]?.handler
        }
        let (status, headers, body) = handler?(request) ?? (404, [:], Data())
        guard let answer = HTTPURLResponse(url: url, statusCode: status, httpVersion: "HTTP/1.1", headerFields: headers) else {
            client?.urlProtocol(self, didFailWithError: URLError(.badServerResponse))
            return
        }
        if (300...399).contains(status), let location = headers["Location"], let next = URL(string: location, relativeTo: url) {
            // Followed: URLSession ends this load and asks again. Refused: the 3xx below is the answer.
            client?.urlProtocol(self, wasRedirectedTo: URLRequest(url: next.absoluteURL), redirectResponse: answer)
        }
        client?.urlProtocol(self, didReceive: answer, cacheStoragePolicy: .notAllowed)
        client?.urlProtocol(self, didLoad: body)
        client?.urlProtocolDidFinishLoading(self)
    }

    override func stopLoading() {}
}
