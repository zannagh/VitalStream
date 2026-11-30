import Foundation

/// Normalises what the user types or the pairing QR code carries into an HTTPS base URL. A missing scheme means
/// HTTPS. Plain HTTP (except to this Mac in debug builds), embedded credentials, queries and fragments are refused.
/// There is no default server: the app talks only to the server its owner names.
public enum ServerURL {
    public static func parse(_ text: String) -> URL? {
        var candidate = text.trimmingCharacters(in: .whitespacesAndNewlines)
        if candidate.isEmpty || candidate.contains(where: \.isWhitespace) {
            return nil
        }
        if !candidate.contains("://") {
            candidate = "https://" + candidate
        }
        guard var parts = URLComponents(string: candidate),
              parts.scheme?.lowercased() == "https" || isLocalDebugServer(parts),
              let host = parts.host, !host.isEmpty,
              parts.user == nil, parts.password == nil,
              parts.query == nil, parts.fragment == nil
        else {
            return nil
        }
        parts.scheme = parts.scheme?.lowercased()
        parts.host = host.lowercased()
        while parts.path.hasSuffix("/") {
            parts.path.removeLast()
        }
        return parts.url
    }

    /// Debug builds only: `http://localhost` or `http://127.0.0.1`, for a server on this Mac.
    private static func isLocalDebugServer(_ parts: URLComponents) -> Bool {
        #if DEBUG
        parts.scheme?.lowercased() == "http" && ["localhost", "127.0.0.1"].contains(parts.host?.lowercased())
        #else
        false
        #endif
    }
}
