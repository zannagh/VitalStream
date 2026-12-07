import CryptoKit
import Foundation

/// A 160-bit recovery code, shown as Crockford base32 in 8 groups of 4. Parsing ignores case, hyphens and spaces,
/// reads I and L as 1 and O as 0, and refuses any other character, including non-ASCII look-alikes.
public struct RecoveryCode: Sendable {
    public static let size = 20
    private static let groupLength = 4

    let key: SymmetricKey

    public init(bytes: Data) throws {
        guard bytes.count == Self.size else {
            throw VS1Error.invalidSecret
        }
        key = SymmetricKey(data: bytes)
    }

    /// A new code from CryptoKit's secure random source. It is shown to the owner once and never sent: only its verifier
    /// (at the move) and a proof bound to a change 4 (at a recovery) leave the phone.
    static func generate() -> RecoveryCode {
        RecoveryCode(key: SymmetricKey(size: SymmetricKeySize(bitCount: size * 8)))
    }

    private init(key: SymmetricKey) {
        self.key = key
    }

    public init(parsing text: String) throws {
        guard let bytes = CrockfordBase32.decode(text, byteCount: Self.size) else {
            throw VS1Error.invalidSecret
        }
        try self.init(bytes: bytes)
    }

    /// `XXXX-XXXX-…`, eight groups of four.
    public func formatted() -> String {
        let text = Array(key.withUnsafeBytes { CrockfordBase32.encode(Data($0)) })
        return stride(from: 0, to: text.count, by: Self.groupLength)
            .map { String(text[$0..<min($0 + Self.groupLength, text.count)]) }
            .joined(separator: "-")
    }
}
