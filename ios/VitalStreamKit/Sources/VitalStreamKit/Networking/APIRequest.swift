import Foundation

/// Builds the request the client sends: the URL under the server's base, JSON in both directions, the caller's headers,
/// and whether the request may use mobile data.
enum APIRequest {
    static func make(
        _ path: String, method: String, body: Data?, headers: [String: String], base: URL, mobileData: Bool
    ) -> URLRequest {
        var request = URLRequest(url: url(for: path, on: base))
        request.httpMethod = method
        request.allowsExpensiveNetworkAccess = mobileData
        request.allowsConstrainedNetworkAccess = mobileData
        request.setValue("application/json", forHTTPHeaderField: "Accept")
        if let body {
            request.httpBody = body
            request.setValue("application/json", forHTTPHeaderField: "Content-Type")
        }
        // The caller's headers come last, so they win over these whatever their case.
        headers.forEach { request.setValue($1, forHTTPHeaderField: $0) }
        return request
    }

    /// `path` appended to `base`; anything after the first `?` is the query, not part of the path.
    static func url(for path: String, on base: URL) -> URL {
        let parts = path.split(separator: "?", maxSplits: 1, omittingEmptySubsequences: false)
        let target = base.appending(path: String(parts.first ?? ""))
        guard parts.count == 2, !parts[1].isEmpty, let query = QueryText.encoded(String(parts[1])),
              var components = URLComponents(url: target, resolvingAgainstBaseURL: false)
        else {
            return target
        }
        components.percentEncodedQuery = query
        return components.url ?? target
    }
}
