import CryptoKit
import Foundation

/// The pinned phone's removal of a passkey: an Ed25519 signature with its upload key over
/// `canon("VS1", "passkey-removal", 2, account, passkey, atMs)` (vector `vs1/passkey-removal.json`), so a copied device
/// token alone cannot remove passkeys. The server checks it against the pinned upload key and its clock.
enum PasskeyRemovalSignature {
    static func message(userId: UUID, passkeyId: UUID, atMs: Int64) throws -> Data {
        try CanonWriter.encode { writer in
            try writer.add(VS1.name)
            try writer.add(VS1.passkeyRemovalLabel)
            try writer.add(PhoneManifest.version)
            try writer.add(userId)
            try writer.add(passkeyId)
            try writer.add(atMs)
        }
    }

    static func sign(userId: UUID, passkeyId: UUID, atMs: Int64, with key: Curve25519.Signing.PrivateKey) throws -> Data {
        try key.signature(for: message(userId: userId, passkeyId: passkeyId, atMs: atMs))
    }
}
