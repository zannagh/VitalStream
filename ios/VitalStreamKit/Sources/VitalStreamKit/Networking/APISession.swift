import Foundation

/// The URL session the client uses instead of `URLSession.shared`: ephemeral, with no response cache and no cookie
/// storage, so nothing a server sends is kept on disk or replayed to it, and no cookie from a web view rides along.
public enum APISession {
    public static func configuration() -> URLSessionConfiguration {
        let configuration = URLSessionConfiguration.ephemeral
        configuration.urlCache = nil
        configuration.requestCachePolicy = .reloadIgnoringLocalCacheData
        configuration.httpCookieStorage = nil
        configuration.httpShouldSetCookies = false
        configuration.httpCookieAcceptPolicy = .never
        configuration.urlCredentialStorage = nil
        return configuration
    }

    public static func make() -> URLSession {
        URLSession(configuration: configuration())
    }
}
