import Foundation

/// Adds no credentials: for requests before pairing.
public struct AnonymousAuthorizer: RequestAuthorizing {
    public init() {}

    public func authorize(_ request: URLRequest) async throws -> URLRequest {
        request
    }
}
