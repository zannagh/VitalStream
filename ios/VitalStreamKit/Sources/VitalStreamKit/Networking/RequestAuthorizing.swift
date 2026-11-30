import Foundation

/// The seam where credentials are added to a request. Pairing (the device credential) plugs in here.
public protocol RequestAuthorizing: Sendable {
    func authorize(_ request: URLRequest) async throws -> URLRequest
}
