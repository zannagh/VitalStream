import CryptoKit
import Foundation

/// Seals and opens sample payloads: ChaCha20-Poly1305 under the batch's data key with a random 12-byte nonce, AAD from
/// `SampleAAD`, plaintext padded to 64-byte buckets. Sealed form: `nonce || ciphertext || tag`. A sample whose user or
/// type does not belong to the data key's user and group is refused before any cryptography runs.
public enum SamplePayloadCipher {
    public static let nonceSize = 12
    public static let tagSize = 16

    public static func seal(_ payload: Data, aad: SampleAAD, dataKey: DataKey) throws -> Data {
        try seal(payload, aad: aad, dataKey: dataKey, nonce: ChaChaPoly.Nonce())
    }

    public static func open(_ sealed: Data, aad: SampleAAD, dataKey: DataKey) throws -> Data {
        try requireMatch(aad, dataKey)
        let paddedLength = sealed.count - nonceSize - tagSize
        guard paddedLength >= PayloadPadding.bucketSize, paddedLength % PayloadPadding.bucketSize == 0 else {
            throw VS1Error.authenticationFailed
        }
        let aadBytes = try aad.encoded(group: dataKey.context.group, dataKeyCommitTag: dataKey.commitTag)
        var padded = Data()
        defer {
            padded.wipe()
        }
        do {
            let box = try ChaChaPoly.SealedBox(combined: sealed)
            padded = try ChaChaPoly.open(box, using: dataKey.key, authenticating: aadBytes)
        } catch {
            throw VS1Error.authenticationFailed
        }
        return try PayloadPadding.unpad(padded)
    }

    /// Seals with a given nonce. Only the vectors fix the nonce; real seals draw it at random. Every seal counts
    /// against the data key's limit.
    static func seal(_ payload: Data, aad: SampleAAD, dataKey: DataKey, nonce: ChaChaPoly.Nonce) throws -> Data {
        try requireMatch(aad, dataKey)
        try dataKey.countSeal()
        let aadBytes = try aad.encoded(group: dataKey.context.group, dataKeyCommitTag: dataKey.commitTag)
        var padded = PayloadPadding.pad(payload)
        defer {
            padded.wipe()
        }
        let box = try ChaChaPoly.seal(padded, using: dataKey.key, nonce: nonce, authenticating: aadBytes)
        return box.combined
    }

    private static func requireMatch(_ aad: SampleAAD, _ dataKey: DataKey) throws {
        guard aad.userId == dataKey.context.userId,
              VS1TypeGroups.group(of: aad.type) == dataKey.context.group
        else {
            throw VS1Error.wrongUserOrGroup
        }
    }
}
