import Foundation

/// How a server answer failed. Carries status codes only, never response bodies, so nothing the server echoes can
/// reach a log through an error.
public enum APIError: Error, Equatable, Sendable {
    /// 401: the credential is revoked, expired or unknown. The client has already reported it.
    case unauthorized
    /// 429, or 503 with `Retry-After`: try again later; `Retry-After` in seconds when the server said.
    case retryLater(after: Int?)
    /// 503 without `Retry-After`: the server cannot vouch for the account's keys (its stored manifest is not the one its
    /// anchor holds, after a restore or a change to its database). Waiting does not fix it, so it is not retried.
    case unvouched
    case status(Int)
    case notHTTP
}
