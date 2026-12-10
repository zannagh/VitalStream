import Foundation

/// Adds whatever credential a request needs before it goes out. The client asks it once per request, after the request
/// is complete, so an authorizer sees the final URL, method and headers.
public protocol RequestAuthorizing: Sendable {
    func authorize(_ request: URLRequest) async throws -> URLRequest
}
