import Foundation
@testable import VitalStreamKit

/// Never answers the first request of a host and answers every later one with 204. Logs each "start", and the "stop" of
/// the first request, per host.
final class HoldingURLProtocol: URLProtocol {
    private static let logs = Locked<[String: [String]]>([:])

    static func session() -> (URLSession, URL) {
        let configuration = APISession.configuration()
        configuration.protocolClasses = [HoldingURLProtocol.self]
        return (URLSession(configuration: configuration), URL(string: "https://\(UUID().uuidString.lowercased()).test")!)
    }

    static func log(for base: URL) -> [String] {
        logs.withLock { $0[base.host() ?? ""] ?? [] }
    }

    private var host: String { request.url?.host() ?? "" }
    private var holds = false

    override class func canInit(with request: URLRequest) -> Bool { true }

    override class func canonicalRequest(for request: URLRequest) -> URLRequest { request }

    override func startLoading() {
        holds = Self.logs.withLock { logs in
            logs[host, default: []].append("start")
            return logs[host]?.count == 1
        }
        guard !holds, let url = request.url,
              let response = HTTPURLResponse(url: url, statusCode: 204, httpVersion: nil, headerFields: nil)
        else {
            return
        }
        client?.urlProtocol(self, didReceive: response, cacheStoragePolicy: .notAllowed)
        client?.urlProtocolDidFinishLoading(self)
    }

    override func stopLoading() {
        if holds {
            Self.logs.withLock { $0[host, default: []].append("stop") }
        }
    }
}
