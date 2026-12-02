import Foundation

/// The URL session the client uses instead of `URLSession.shared`: ephemeral, with no response cache and no cookie
/// storage, so nothing a server sends is kept on disk or replayed to it, and no cookie from a web view rides along.
public enum APISession {
    /// The least time a request gets, and the slowest connection (bytes per second) an upload still gets through on.
    static let shortestLimit: Duration = .seconds(130)
    static let slowestUpload = 4096
    /// The session's own limit for any request. It cannot be set per request, so it is only a backstop behind `limit`,
    /// longer than a full batch (1 MiB of ciphertext, about 1.5 MB as JSON) takes.
    static let resourceLimit: TimeInterval = 900

    /// How long a request may take in all: a minute, and the time its body needs on the slowest connection.
    static func limit(forBody bytes: Int) -> Duration {
        max(shortestLimit, .seconds(60) + .seconds(bytes / slowestUpload))
    }

    public static func configuration() -> URLSessionConfiguration {
        let configuration = URLSessionConfiguration.ephemeral
        configuration.urlCache = nil
        configuration.requestCachePolicy = .reloadIgnoringLocalCacheData
        configuration.httpCookieStorage = nil
        configuration.httpShouldSetCookies = false
        configuration.httpCookieAcceptPolicy = .never
        configuration.urlCredentialStorage = nil
        // Without data for this long a request fails; and it never takes longer than the resource limit (the system's
        // default is a week). `APIClient` gives each request its own, shorter limit.
        configuration.timeoutIntervalForRequest = 60
        configuration.timeoutIntervalForResource = resourceLimit
        configuration.waitsForConnectivity = false
        return configuration
    }

    public static func make() -> URLSession {
        URLSession(configuration: configuration())
    }
}
