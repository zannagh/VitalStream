import CryptoKit
import Foundation

/// The old identity key's part in a change of identity key: the key itself signs the change, or its signature over the
/// change was made earlier (the move signs it when it makes the plan, so the old key need not be kept). An earlier signature
/// is checked against the change it is used for.
struct KeyChangeSigner: Sendable {
    let publicKey: Data
    private let sign: @Sendable (Data) throws -> Data

    init(key: Curve25519.Signing.PrivateKey) {
        publicKey = key.publicKey.rawRepresentation
        sign = { try key.signature(for: $0) }
    }

    init(publicKey: Data, signature: Data) {
        self.publicKey = publicKey
        sign = { message in
            guard Ed25519Signature.isValid(signature, of: message, publicKey: publicKey) else {
                throw VS1Error.unacceptableKey
            }
            return signature
        }
    }

    /// The old key's signature over the change to `manifest`, made now, so the old key can go.
    static func signedAhead(_ manifest: PhoneManifest, by key: Curve25519.Signing.PrivateKey) throws -> KeyChangeSigner {
        var change = manifest
        change.previousIdentityKey = key.publicKey.rawRepresentation
        change.previousIdentitySignature = Data()
        let publicKey = key.publicKey.rawRepresentation
        return KeyChangeSigner(publicKey: publicKey, signature: try key.signature(for: try change.changeMessage()))
    }

    func signature(for message: Data) throws -> Data {
        try sign(message)
    }
}
