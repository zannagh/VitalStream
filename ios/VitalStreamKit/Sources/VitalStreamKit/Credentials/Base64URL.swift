import Foundation

/// The URL-safe base64 alphabet without padding (RFC 4648, section 5), used by the device credential and WebAuthn.
public enum Base64URL {
    public static func encode(_ data: Data) -> String {
        String(data.base64EncodedString().compactMap { character -> Character? in
            switch character {
            case "+": "-"
            case "/": "_"
            case "=": nil
            default: character
            }
        })
    }

    /// The bytes, or nil for text that is not base64url (with or without padding).
    public static func decode(_ text: String) -> Data? {
        let standard = String(text.map { $0 == "-" ? "+" : $0 == "_" ? "/" : $0 })
        let padded = standard.padding(toLength: (standard.count + 3) / 4 * 4, withPad: "=", startingAt: 0)
        return Data(base64Encoded: padded)
    }
}
