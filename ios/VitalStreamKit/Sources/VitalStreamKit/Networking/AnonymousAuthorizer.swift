import Foundation

/// The authorizer for calls made before the phone holds a credential: the request goes out as it is.
public struct AnonymousAuthorizer: RequestAuthorizing {
    public init() {}

    public func authorize(_ request: URLRequest) async throws -> URLRequest {
        request
    }
}
