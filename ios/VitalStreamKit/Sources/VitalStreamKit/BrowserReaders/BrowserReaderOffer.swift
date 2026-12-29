import Foundation

/// What a browser's approval QR holds (`docs/web-reading.md`, vector `vs1/browser-qr.json`). The phone takes the browser's
/// public key from here, never from the server, so a server cannot swap in a key of its own.
public struct BrowserReaderOffer: Equatable, Sendable {
    public static let type = "vs-browser-reader"
    static let fields: Set<String> = ["v", "type", "server", "account", "request", "key", "secret"]
    static let secretSize = 16
    /// A real QR text is under 300 bytes; anything longer is refused before it is parsed.
    public static let maxTextBytes = 1024

    public let server: String
    public let accountId: UUID
    public let requestId: UUID
    public let publicKey: Data
    public let secret: Data

    /// Reads the QR text strictly: exactly the listed fields, version 1, canonical encodings, an acceptable key.
    public init(parsing text: String) throws {
        guard text.utf8.count <= Self.maxTextBytes,
              let json = try? JSONSerialization.jsonObject(with: Data(text.utf8)) as? [String: Any],
              Set(json.keys) == Self.fields,
              Self.hasExactFieldCount(text),
              let version = json["v"] as? NSNumber, CFGetTypeID(version) != CFBooleanGetTypeID(), version.stringValue == "1",
              json["type"] as? String == Self.type,
              let server = json["server"] as? String, Self.isOrigin(server),
              let account = (json["account"] as? String).flatMap(Self.uuid),
              let request = (json["request"] as? String).flatMap(Self.uuid),
              let key = (json["key"] as? String).flatMap(Self.base64URL), key.count == 32, PublicKeyRules.isAcceptableX25519(key),
              let secret = (json["secret"] as? String).flatMap(Self.base64URL), secret.count == Self.secretSize
        else {
            throw BrowserReaderOfferError.malformed
        }
        (self.server, accountId, requestId, publicKey, self.secret) = (server, account, request, key, secret)
    }

    /// The browser key's eight words, which its page shows too.
    public func words() throws -> [String] {
        try FingerprintWords.words(for: Fingerprint.of(publicKey, role: .browserReader))
    }

    /// Refuses an offer for another server than the one this phone is paired with, or for another account than its own
    /// (from its pin, never from the QR).
    public func requireFor(server pairedOrigin: String, account ownAccount: UUID) throws {
        guard server == pairedOrigin else { throw BrowserReaderOfferError.otherServer }
        guard accountId == ownAccount else { throw BrowserReaderOfferError.otherAccount }
    }

    // An https origin: scheme, host and perhaps a port; nothing else.
    static func isOrigin(_ text: String) -> Bool {
        guard let parts = URLComponents(string: text), parts.scheme == "https", let host = parts.host, !host.isEmpty else { return false }
        return parts.path.isEmpty && parts.query == nil && parts.fragment == nil && parts.user == nil && parts.password == nil
    }

    static func uuid(_ text: String) -> UUID? {
        UUID(uuidString: text).flatMap { $0.uuidString.lowercased() == text ? $0 : nil }
    }

    // JSONSerialization collapses repeated keys. Count member names in this flat object before accepting it.
    private static func hasExactFieldCount(_ text: String) -> Bool {
        let strings = text.matches(of: /"(?:[^"\\]|\\.)*"/)
        return strings.filter { text[$0.range.upperBound...].drop(while: { $0.isWhitespace }).first == ":" }.count == fields.count
    }

    // Base64url without padding, in its one encoding.
    static func base64URL(_ text: String) -> Data? {
        guard text.allSatisfy({ $0.isASCII && ($0.isLetter || $0.isNumber || $0 == "-" || $0 == "_") }) else { return nil }
        var standard = text.replacingOccurrences(of: "-", with: "+").replacingOccurrences(of: "_", with: "/")
        standard += String(repeating: "=", count: (4 - standard.count % 4) % 4)
        guard let data = Data(base64Encoded: standard) else { return nil }
        let back = data.base64EncodedString().replacingOccurrences(of: "+", with: "-").replacingOccurrences(of: "/", with: "_")
        return back.trimmingCharacters(in: CharacterSet(charactersIn: "=")) == text ? data : nil
    }
}

public enum BrowserReaderOfferError: Error, Equatable, Sendable {
    /// Not a browser reader QR, or one that breaks a rule.
    case malformed
    /// The browser is signed in to another server than the one this phone is paired with.
    case otherServer
    /// The browser is signed in to another account.
    case otherAccount
}
