import Foundation

/// The per-request delegate that decides redirects. One is followed only when it keeps the scheme, host and port of the
/// base URL and stays at or under its path, so a credential is never sent anywhere else; a refused redirect reaches the
/// client as its 3xx status. It also reports each part of a request body that went out.
public final class SameOriginRedirects: NSObject, URLSessionTaskDelegate, Sendable {
    private let base: URL
    private let onSent: @Sendable () -> Void

    public init(base: URL, onSent: @escaping @Sendable () -> Void = {}) {
        self.base = base
        self.onSent = onSent
    }

    public func urlSession(
        _ session: URLSession, task: URLSessionTask, didSendBodyData bytesSent: Int64, totalBytesSent: Int64,
        totalBytesExpectedToSend: Int64
    ) {
        onSent()
    }

    public func urlSession(
        _ session: URLSession, task: URLSessionTask, willPerformHTTPRedirection response: HTTPURLResponse,
        newRequest request: URLRequest, completionHandler: @escaping @Sendable (URLRequest?) -> Void
    ) {
        completionHandler(Self.allows(from: base, to: request.url) ? request : nil)
    }

    /// Whether a redirect from under `base` to `target` may be followed.
    public static func allows(from base: URL?, to target: URL?) -> Bool {
        guard let base, let target, origin(of: base) == origin(of: target) else {
            return false
        }
        // A server may decode %2e and %2f after this check and climb out of the base path, so they are never allowed.
        let raw = target.path(percentEncoded: true).lowercased()
        if raw.contains("%2e") || raw.contains("%2f") {
            return false
        }
        // Empty segments count: `//vs/x` is not under `/vs`. Only the base's trailing slashes are dropped.
        var root = segments(of: base)
        while root.last == "" {
            root.removeLast()
        }
        let path = segments(of: target)
        return path.count >= root.count && Array(path.prefix(root.count)) == root
    }

    private static func origin(of url: URL) -> [String?] {
        [url.scheme?.lowercased(), url.host()?.lowercased(), url.port.map(String.init)]
    }

    // The path's segments after `.` and `..` are resolved, empty ones included.
    private static func segments(of url: URL) -> [String] {
        url.standardized.path().split(separator: "/", omittingEmptySubsequences: false).map(String.init)
    }
}
