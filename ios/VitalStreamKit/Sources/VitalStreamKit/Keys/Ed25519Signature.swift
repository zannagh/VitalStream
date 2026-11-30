import CryptoKit
import Foundation

/// Ed25519 (RFC 8032) verification with the rules VS1 requires on top of CryptoKit: the public key must pass
/// `PublicKeyRules` and the signature's scalar `s` must be below the group order L, so a signature has exactly one
/// accepted encoding on every platform.
public enum Ed25519Signature {
    public static let signatureSize = 64
    public static let publicKeySize = 32

    /// The group order L = 2^252 + 27742317777372353535851937790883648493, little-endian.
    static let groupOrder: [UInt8] = [
        0xed, 0xd3, 0xf5, 0x5c, 0x1a, 0x63, 0x12, 0x58, 0xd6, 0x9c, 0xf7, 0xa2, 0xde, 0xf9, 0xde, 0x14,
        0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x10,
    ]

    public static func isValid(_ signature: Data, of message: Data, publicKey: Data) -> Bool {
        guard signature.count == signatureSize,
              PublicKeyRules.isAcceptableEd25519(publicKey),
              PublicKeyRules.isLessThan(Array(signature.suffix(32)), groupOrder),
              let key = try? Curve25519.Signing.PublicKey(rawRepresentation: publicKey)
        else {
            return false
        }
        return key.isValidSignature(signature, for: message)
    }
}
