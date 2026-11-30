import Foundation

/// The bytes a passphrase is stretched from: UTF-8 of its NFC normalization, so the same phrase typed on different
/// keyboards (precomposed or decomposed accents) gives the same key.
public enum PassphraseEncoding {
    public static func bytes(_ passphrase: String) throws -> Data {
        let bytes = Data(passphrase.precomposedStringWithCanonicalMapping.utf8)
        guard !bytes.isEmpty else {
            throw VS1Error.invalidSecret
        }
        return bytes
    }

    /// Refuses salts other than 16 bytes, before any stretching runs.
    public static func ensureSalt(_ salt: Data) throws {
        guard salt.count == KdfParameters.saltSize else {
            throw VS1Error.kdfOutOfRange
        }
    }
}
