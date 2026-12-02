import Foundation

/// The URL session the client uses instead of `URLSession.shared`: ephemeral, with no response cache and no cookie
/// storage, so nothing a server sends is kept on disk or replayed to it, and no cookie from a web view rides along.
public enum APISession {
    /// Beyond the session's own limits: a request that never calls back is given up on.
    static let requestLimit: Duration = .seconds(130)

    public static func configuration() -> URLSessionConfiguration {
        let configuration = URLSessionConfiguration.ephemeral
        configuration.urlCache = nil
        configuration.requestCachePolicy = .reloadIgnoringLocalCacheData
        configuration.httpCookieStorage = nil
        configuration.httpShouldSetCookies = false
        configuration.httpCookieAcceptPolicy = .never
        configuration.urlCredentialStorage = nil
        // Without data for this long a request fails; and it never takes longer than the resource limit (the system's
        // default is a week).
        configuration.timeoutIntervalForRequest = 60
        configuration.timeoutIntervalForResource = 120
        configuration.waitsForConnectivity = false
        return configuration
    }

    public static func make() -> URLSession {
        URLSession(configuration: configuration())
    }
}
