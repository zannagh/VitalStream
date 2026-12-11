import Foundation

/// A server the phone can pair with: a bare origin (scheme, ASCII host, optional port), which is what the server calls
/// its public origin. A path is refused, and so is a host with non-ASCII characters, so the host shown for
/// confirmation can never hold look-alike letters.
public struct ServerAddress: Equatable, Sendable, Codable {
    public let url: URL

    public init?(_ text: String) {
        guard text.utf8.allSatisfy({ $0 < 0x80 && $0 != UInt8(ascii: "%") }),
              let url = ServerURL.parse(text), url.path.isEmpty,
              let host = url.host(percentEncoded: true), !host.contains("%")
        else {
            return nil
        }
        self.url = url
    }

    /// The host alone, shown in large type.
    public var host: String {
        url.host(percentEncoded: true) ?? ""
    }

    /// The `Origin` header exactly as the server expects it: the default port is left out.
    public var origin: String {
        let scheme = url.scheme ?? "https"
        let shownHost = host.contains(":") && !host.hasPrefix("[") ? "[\(host)]" : host
        let standard = scheme == "https" ? 443 : 80
        let port = url.port.flatMap { $0 == standard ? nil : ":\($0)" } ?? ""
        return "\(scheme)://\(shownHost)\(port)"
    }

    /// This server (a scanned code's) and `chosen`, when they differ, for "This code is for X, not Y": the hosts, or the
    /// whole origins when only the port differs.
    public func mismatch(chosen: ServerAddress?) -> (code: String, chosen: String)? {
        guard let chosen, chosen != self else {
            return nil
        }
        return chosen.host == host ? (origin, chosen.origin) : (host, chosen.host)
    }

    public init(from decoder: any Decoder) throws {
        let text = try decoder.singleValueContainer().decode(String.self)
        guard let address = ServerAddress(text) else {
            throw DecodingError.dataCorrupted(.init(codingPath: decoder.codingPath, debugDescription: "Not a server."))
        }
        self = address
    }

    public func encode(to encoder: any Encoder) throws {
        var container = encoder.singleValueContainer()
        try container.encode(url.absoluteString)
    }

    public static func == (lhs: ServerAddress, rhs: ServerAddress) -> Bool {
        lhs.origin == rhs.origin
    }
}
