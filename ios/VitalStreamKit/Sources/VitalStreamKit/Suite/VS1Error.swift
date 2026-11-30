import Foundation

/// Why a VS1 operation refused its input. Cases name the rule that failed, never key material or payload content.
public enum VS1Error: Error, Equatable, Sendable {
    /// A canonical encoding is malformed: a length runs past the end, a field has the wrong size, or bytes are left over.
    case malformedEncoding
    /// A field cannot be encoded: too long, not printable ASCII where an identifier is required, or empty.
    case invalidField
    /// A public key is not acceptable (wrong size, not canonical, or of small order).
    case unacceptableKey
    /// Authenticated decryption failed: wrong key, nonce, AAD or ciphertext.
    case authenticationFailed
    /// The data key's commitment tag does not match the key.
    case commitmentMismatch
    /// The sample's user or type does not belong to the data key's user and group.
    case wrongUserOrGroup
    /// The group or type is not in the VS1 type-group map.
    case unknownGroup
    /// The data key has sealed `DataKey.maxSeals` payloads; the batch needs a new data key.
    case sealLimitReached
    /// The padded plaintext does not carry a valid 64-byte-bucket padding.
    case invalidPadding
    /// The KDF parameters of a wrap are outside the allowed range.
    case kdfOutOfRange
    /// A secret is too short or empty.
    case invalidSecret
}
