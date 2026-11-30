import Foundation

/// The cookies of one short sign-in, held in memory only: the server's `__Host-` cookies and nothing else.
struct SessionCookies {
    private var values: [String: String] = [:]

    var header: String? {
        values.isEmpty ? nil : values.sorted { $0.key < $1.key }.map { "\($0.key)=\($0.value)" }.joined(separator: "; ")
    }

    mutating func take(from response: HTTPURLResponse, url: URL) {
        guard let text = response.value(forHTTPHeaderField: "Set-Cookie") else {
            return
        }
        for cookie in HTTPCookie.cookies(withResponseHeaderFields: ["Set-Cookie": text], for: url)
        where cookie.name.hasPrefix("__Host-") {
            let expired = cookie.expiresDate.map { $0 <= Date() } ?? false
            values[cookie.name] = cookie.value.isEmpty || expired ? nil : cookie.value
        }
    }

    mutating func clear() {
        values = [:]
    }
}
