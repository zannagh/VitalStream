import Foundation

/// What a status code means to the client: nothing for a success, otherwise the error to throw.
enum APIStatus {
    static func error(for response: HTTPURLResponse) -> APIError? {
        let retryAfter = response.value(forHTTPHeaderField: "Retry-After")
        switch response.statusCode {
        case 200...299:
            return nil
        case 401:
            return .unauthorized
        case 503 where retryAfter == nil:
            // A busy server says when to come back; one that does not cannot vouch for the account's keys.
            return .unvouched
        case 429, 503:
            return .retryLater(after: retryAfter.flatMap(Int.init))
        case let other:
            return .status(other)
        }
    }
}
