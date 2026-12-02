import Foundation

/// Follows a redirect only to the same scheme, host and port, and only to a path under the base URL's path. Anything
/// else (another host, HTTPS to HTTP, another app on the same host) is refused, so a credential never travels anywhere
/// but the server it was meant for; the client then sees the redirect as an error status.
public final class SameOriginRedirects: NSObject, URLSessionTaskDelegate, Sendable {
    private let base: URL

    private let onSent: @Sendable () -> Void

    /// `onSent` is called each time a part of the request body went out.
    public init(base: URL, onSent: @escaping @Sendable () -> Void = {}) {
        self.base = base
        self.onSent = onSent
    }

    public func urlSession(
        _ session: URLSession,
        task: URLSessionTask,
        didSendBodyData bytesSent: Int64,
        totalBytesSent: Int64,
        totalBytesExpectedToSend: Int64
    ) {
        onSent()
    }

    public func urlSession(
        _ session: URLSession,
        task: URLSessionTask,
        willPerformHTTPRedirection response: HTTPURLResponse,
        newRequest request: URLRequest,
        completionHandler: @escaping @Sendable (URLRequest?) -> Void
    ) {
        completionHandler(Self.allows(from: base, to: request.url) ? request : nil)
    }

    /// Whether `target` has the scheme, host and port of `base` and a path at or below `base`'s path (after resolving
    /// `.` and `..` segments).
    public static func allows(from base: URL?, to target: URL?) -> Bool {
        guard let base, let target else {
            return false
        }
        guard base.scheme?.lowercased() == target.scheme?.lowercased(),
              base.host()?.lowercased() == target.host()?.lowercased(),
              base.port == target.port
        else {
            return false
        }
        // Encoded dots and slashes could climb out of the base path after a server decodes them: refuse them outright.
        let encoded = target.path(percentEncoded: true).lowercased()
        guard !encoded.contains("%2e"), !encoded.contains("%2f") else {
            return false
        }
        return isUnder(target.standardized.path(), base: base.standardized.path())
    }

    private static func isUnder(_ path: String, base: String) -> Bool {
        var root = base
        while root.hasSuffix("/") {
            root.removeLast()
        }
        return root.isEmpty || path == root || path.hasPrefix(root + "/")
    }
}
