import CryptoKit
import Foundation

/// The phone's key seals: private keys under the root key, and the root key under the recovery code.
/// Layout: `salt(32) ‖ ciphertext(32) ‖ tag(16)`.
enum PhoneKeySeal {
    static let saltSize = 32
    static let sealedSize = 80
    private static let nonce = Data(count: 12)

    /// Seals `content` with a fresh salt, if it belongs to the slot. Test vectors pass their own salt.
    static func seal(_ content: Data, under secret: SymmetricKey, context: KeySealContext, salt: Data? = nil) throws -> Data {
        let salt = salt ?? SymmetricKey(size: .bits256).withUnsafeBytes { Data($0) }
        guard salt.count == saltSize, context.fits(content) else {
            throw VS1Error.invalidSecret
        }
        let key = try derive(secret, salt: salt, context: context)
        let box = try ChaChaPoly.seal(content, using: key, nonce: try ChaChaPoly.Nonce(data: nonce),
                                      authenticating: context.encoded)
        return salt + box.ciphertext + box.tag
    }

    /// Opens a seal. The content must belong to the slot; the caller wipes it.
    static func open(_ sealed: Data, under secret: SymmetricKey, context: KeySealContext) throws -> Data {
        guard sealed.count == sealedSize else {
            throw VS1Error.authenticationFailed
        }
        let key = try derive(secret, salt: Data(sealed.prefix(saltSize)), context: context)
        guard let box = try? ChaChaPoly.SealedBox(combined: nonce + sealed.dropFirst(saltSize)),
              var content = try? ChaChaPoly.open(box, using: key, authenticating: context.encoded)
        else {
            throw VS1Error.authenticationFailed
        }
        guard context.fits(content) else {
            content.wipe()
            throw VS1Error.authenticationFailed
        }
        return content
    }

    /// A fresh salt gives every seal its own key, so the fixed nonce is used once per key.
    private static func derive(_ secret: SymmetricKey, salt: Data, context: KeySealContext) throws -> SymmetricKey {
        guard secret.bitCount == context.secretSize * 8 else {
            throw VS1Error.invalidSecret
        }
        return HKDF<SHA256>.deriveKey(inputKeyMaterial: secret, salt: salt, info: context.encoded, outputByteCount: 32)
    }
}
