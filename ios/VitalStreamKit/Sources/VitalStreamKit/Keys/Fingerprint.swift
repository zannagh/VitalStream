import CryptoKit
import Foundation

/// Fingerprint of a public key as the pairing QR code and the web UI show it:
/// `SHA-256(canon("VS1", "fingerprint", role, public_key))`.
public enum Fingerprint {
    public static func of(_ publicKey: Data, role: KeyRole) throws -> Data {
        guard publicKey.count == Ed25519Signature.publicKeySize else {
            throw VS1Error.unacceptableKey
        }
        let encoded = try CanonWriter.encode { writer in
            try writer.add(VS1.name)
            try writer.add(VS1.fingerprintLabel)
            try writer.add(role.rawValue)
            try writer.add(publicKey)
        }
        return Data(SHA256.hash(data: encoded))
    }
}
