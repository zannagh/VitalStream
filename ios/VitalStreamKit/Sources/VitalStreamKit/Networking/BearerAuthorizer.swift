import Foundation

/// Sends a credential the way the server expects it: `Authorization: Bearer <credential>`.
public struct BearerAuthorizer: RequestAuthorizing {
    private let credential: String

    public init(credential: String) {
        self.credential = credential
    }

    public func authorize(_ request: URLRequest) async throws -> URLRequest {
        var request = request
        request.setValue("Bearer \(credential)", forHTTPHeaderField: "Authorization")
        return request
    }
}
