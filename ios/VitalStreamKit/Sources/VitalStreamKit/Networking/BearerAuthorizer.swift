import Foundation

/// Puts a credential in the `Authorization` header as a bearer token, the only form the server reads.
public struct BearerAuthorizer: RequestAuthorizing {
    private let header: String

    public init(credential: String) {
        header = "Bearer " + credential
    }

    public func authorize(_ request: URLRequest) async throws -> URLRequest {
        var authorized = request
        authorized.setValue(header, forHTTPHeaderField: "Authorization")
        return authorized
    }
}
