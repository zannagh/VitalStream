import CryptoKit
import Foundation

/// The data-key commitment: `commit_key = HKDF-SHA256(ikm = data key, salt = none, info = canon("VS1", "commit"))`,
/// `tag = HMAC-SHA256(commit_key, canon("VS1", "commit"))`. Checked before a data key is used, so a sealed data key
/// cannot open to two different keys.
public enum KeyCommitment {
    public static let tagSize = 32

    public static func tag(for dataKey: SymmetricKey) throws -> Data {
        let label = try label()
        let mac = HMAC<SHA256>.authenticationCode(for: label, using: try commitKey(for: dataKey, label: label))
        return Data(mac)
    }

    /// Whether `tag` commits to `dataKey`, compared in constant time.
    public static func verify(_ tag: Data, for dataKey: SymmetricKey) throws -> Bool {
        let label = try label()
        guard tag.count == tagSize else {
            return false
        }
        return HMAC<SHA256>.isValidAuthenticationCode(tag, authenticating: label, using: try commitKey(for: dataKey, label: label))
    }

    private static func label() throws -> Data {
        try CanonWriter.encode { writer in
            try writer.add(VS1.name)
            try writer.add(VS1.commitmentLabel)
        }
    }

    private static func commitKey(for dataKey: SymmetricKey, label: Data) throws -> SymmetricKey {
        HKDF<SHA256>.deriveKey(inputKeyMaterial: dataKey, info: label, outputByteCount: tagSize)
    }
}
