import CryptoKit
import Foundation

/// HPKE (RFC 9180) base mode as VS1 uses it: DHKEM(X25519, HKDF-SHA256), HKDF-SHA256, ChaCha20-Poly1305, one message
/// per encapsulation. Built on CryptoKit's HPKE.
public enum VS1HPKE {
    public static let ciphersuite = HPKE.Ciphersuite(kem: .Curve25519_HKDF_SHA256, kdf: .HKDF_SHA256, aead: .chaChaPoly)
    public static let encapsulatedKeySize = 32
    public static let tagSize = 16

    /// Seals `plaintext` to `recipient` with a fresh ephemeral key.
    public static func seal<Plaintext: DataProtocol>(
        _ plaintext: Plaintext,
        to recipient: Curve25519.KeyAgreement.PublicKey,
        info: Data,
        aad: Data = Data()
    ) throws -> HPKESealed {
        var sender = try HPKE.Sender(recipientKey: recipient, ciphersuite: ciphersuite, info: info)
        let ciphertext = try sender.seal(plaintext, authenticating: aad)
        return HPKESealed(encapsulatedKey: sender.encapsulatedKey, ciphertext: ciphertext)
    }

    /// Opens a single-message HPKE ciphertext. `enc` must pass the X25519 key rules (as on the server, a small-order key
    /// would give an all-zero shared secret). Any failure is `VS1Error.authenticationFailed`.
    public static func open(
        _ sealed: HPKESealed,
        with recipient: Curve25519.KeyAgreement.PrivateKey,
        info: Data,
        aad: Data = Data()
    ) throws -> Data {
        guard sealed.encapsulatedKey.count == encapsulatedKeySize,
              PublicKeyRules.isAcceptableX25519(sealed.encapsulatedKey),
              sealed.ciphertext.count >= tagSize
        else {
            throw VS1Error.authenticationFailed
        }
        do {
            var context = try HPKE.Recipient(
                privateKey: recipient,
                ciphersuite: ciphersuite,
                info: info,
                encapsulatedKey: sealed.encapsulatedKey
            )
            return try context.open(sealed.ciphertext, authenticating: aad)
        } catch {
            throw VS1Error.authenticationFailed
        }
    }
}
