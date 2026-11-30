import Foundation

/// How a server answer failed. Carries status codes only, never response bodies, so nothing the server echoes can
/// reach a log through an error.
public enum APIError: Error, Equatable, Sendable {
    /// 401: the credential is revoked, expired or unknown. The client has already reported it.
    case unauthorized
    /// 429 or 503: try again later; `Retry-After` in seconds when the server said.
    case retryLater(after: Int?)
    case status(Int)
    case notHTTP
}
