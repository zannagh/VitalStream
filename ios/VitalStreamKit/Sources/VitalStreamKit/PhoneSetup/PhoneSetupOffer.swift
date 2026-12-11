import Foundation

/// What the setup QR on the web page holds (`docs/phone-keys.md`, vector `vs1/setup-qr.json`): the server, the account
/// that waits for its first phone, the one-time setup code and the fingerprint of the server's queue-signing key, which
/// the phone pins. There is no identity key fingerprint: the account has no keys until this phone makes them. It holds a
/// code, so it never prints itself. The recovery QR (`recoveryType`, vector `vs1/recovery-qr.json`) has the same shape;
/// its code makes this app the recovery device of an account whose phone holds its keys.
public struct PhoneSetupOffer: Equatable, Sendable, CustomStringConvertible, CustomDebugStringConvertible {
    public static let type = "vs-setup"
    public static let recoveryType = "vs-recovery"
    static let fields: Set<String> = ["v", "type", "server", "account", "code", "qsk"]
    static let codeSize = 16

    public let server: ServerAddress
    public let accountId: UUID
    /// The code as the QR carries it (base64url): what `POST /sync/v1/setup/enrol` sends.
    let codeText: String
    public let code: Data
    public let queueSigningKeyFingerprint: Data

    public var description: String { "PhoneSetupOffer" }
    public var debugDescription: String { description }

    /// Reads the QR text strictly: exactly the listed fields, version 1, `type`, canonical encodings, a 16-byte code.
    public init(parsing text: String, type: String = Self.type) throws(BrowserReaderOfferError) {
        guard text.utf8.count <= BrowserReaderOffer.maxTextBytes,
              let json = try? JSONSerialization.jsonObject(with: Data(text.utf8)) as? [String: Any],
              Set(json.keys) == Self.fields,
              let version = json["v"] as? NSNumber, CFGetTypeID(version) != CFBooleanGetTypeID(), !CFNumberIsFloatType(version),
              version.stringValue == "1",
              json["type"] as? String == type,
              let origin = json["server"] as? String, BrowserReaderOffer.isOrigin(origin),
              let server = ServerAddress(origin),
              let account = (json["account"] as? String).flatMap(BrowserReaderOffer.uuid),
              let codeText = json["code"] as? String,
              let code = BrowserReaderOffer.base64URL(codeText), code.count == Self.codeSize,
              let qsk = (json["qsk"] as? String).flatMap(Self.lowercaseHex), qsk.count == 32
        else {
            throw .malformed
        }
        (self.server, accountId, self.codeText, self.code, queueSigningKeyFingerprint) = (server, account, codeText, code, qsk)
    }

    /// Lowercase hex digits only, two per byte.
    private static func lowercaseHex(_ text: String) -> Data? {
        let digits = Array(text.utf8)
        guard digits.count.isMultiple(of: 2), text.allSatisfy({ "0123456789abcdef".contains($0) }) else {
            return nil
        }
        var bytes = Data(capacity: digits.count / 2)
        for index in stride(from: 0, to: digits.count, by: 2) {
            guard let byte = UInt8(String(decoding: digits[index...index + 1], as: UTF8.self), radix: 16) else {
                return nil
            }
            bytes.append(byte)
        }
        return bytes
    }
}
