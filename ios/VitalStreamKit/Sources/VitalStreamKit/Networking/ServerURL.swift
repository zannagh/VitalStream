import Foundation

/// Turns a server address, as typed or as a pairing QR code carries it, into the HTTPS base URL the app talks to. No
/// scheme means HTTPS; anything with credentials, a query or a fragment is refused, as is plain HTTP except to this Mac
/// in a debug build. The app has no server of its own: it only ever uses the one its owner gives.
public enum ServerURL {
    public static func parse(_ text: String) -> URL? {
        let address = text.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !address.isEmpty, address.rangeOfCharacter(from: .whitespacesAndNewlines) == nil else {
            return nil
        }
        guard var components = URLComponents(string: address.contains("://") ? address : "https://" + address),
              let scheme = components.scheme?.lowercased(), let host = components.host?.lowercased(), !host.isEmpty,
              isAllowed(scheme: scheme, host: host),
              components.user == nil, components.password == nil, components.query == nil, components.fragment == nil
        else {
            return nil
        }
        components.scheme = scheme
        components.host = host
        components.path = String(components.path.reversed().drop { $0 == "/" }.reversed())
        return components.url
    }

    private static func isAllowed(scheme: String, host: String) -> Bool {
        if scheme == "https" {
            return true
        }
        #if DEBUG
        return scheme == "http" && (host == "localhost" || host == "127.0.0.1")
        #else
        return false
        #endif
    }
}
