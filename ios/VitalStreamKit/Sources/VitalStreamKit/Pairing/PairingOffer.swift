import Foundation

/// What the server hands out for pairing, as the QR code's JSON or as the answer to the phone's own request: the
/// server, a single-use code, its expiry, and the fingerprints the phone pins. It holds a code, so it never prints
/// itself.
public struct PairingOffer: Equatable, Sendable, CustomStringConvertible, CustomDebugStringConvertible {
    public let server: ServerAddress
    public let code: String
    public let expiresAt: Date
    public let identityKeyFingerprint: Data
    public let queueSigningKeyFingerprint: Data

    public var description: String { "PairingOffer" }
    public var debugDescription: String { description }

    /// A longer text is not a pairing code of ours.
    static let maxLength = 2048
    /// How far the phone's clock may run ahead before a fresh code looks expired; the server decides for real.
    static let clockSkew: TimeInterval = 5 * 60

    private struct Wire: Decodable {
        let serverUrl: String
        let code: String
        let expiresAt: String
        let identityKeyFingerprint: String
        let queueSigningKeyFingerprint: String
    }

    public static func parse(_ text: String, now: Date = Date()) throws(PairingOfferError) -> PairingOffer {
        guard text.utf8.count <= maxLength,
              let wire = try? JSONDecoder().decode(Wire.self, from: Data(text.utf8))
        else {
            throw .notAPairingCode
        }
        guard let server = ServerAddress(wire.serverUrl) else {
            throw .unusableServer
        }
        guard isPlausibleCode(wire.code),
              let identity = fingerprint(wire.identityKeyFingerprint),
              let queueSigning = fingerprint(wire.queueSigningKeyFingerprint),
              let expiresAt = date(wire.expiresAt)
        else {
            throw .notAPairingCode
        }
        guard expiresAt.addingTimeInterval(clockSkew) > now else {
            throw .expired
        }
        return PairingOffer(
            server: server,
            code: wire.code,
            expiresAt: expiresAt,
            identityKeyFingerprint: identity,
            queueSigningKeyFingerprint: queueSigning
        )
    }

    private static func isPlausibleCode(_ code: String) -> Bool {
        !code.isEmpty && code.utf8.count <= 128 && code.allSatisfy {
            $0.isASCII && ($0.isLetter || $0.isNumber || $0 == "-" || $0 == "_")
        }
    }

    /// 32 bytes as 64 lowercase hex digits.
    private static func fingerprint(_ hex: String) -> Data? {
        let digits = Array(hex.utf8)
        guard digits.count == 64, hex.allSatisfy({ "0123456789abcdef".contains($0) }) else {
            return nil
        }
        var bytes = Data()
        for index in stride(from: 0, to: digits.count, by: 2) {
            guard let byte = UInt8(String(decoding: digits[index...index + 1], as: UTF8.self), radix: 16) else {
                return nil
            }
            bytes.append(byte)
        }
        return bytes
    }

    /// The server writes up to seven fractional digits, more than the ISO 8601 parser takes: they are dropped.
    private static func date(_ text: String) -> Date? {
        let whole = text.replacingOccurrences(of: #"\.\d+"#, with: "", options: .regularExpression)
        return ISO8601DateFormatter().date(from: whole)
    }
}
