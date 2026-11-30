import CryptoKit
import Foundation

/// An opened or new data key (DEK) with the context it is bound to and its commitment tag. The key stays inside a
/// CryptoKit `SymmetricKey`.
public struct DataKey: Sendable {
    public static let size = 32

    public let key: SymmetricKey
    public let context: DataKeyContext
    public let commitTag: Data

    /// Wraps `key` after computing its commitment tag.
    public init(key: SymmetricKey, context: DataKeyContext) throws {
        guard key.bitCount == Self.size * 8 else {
            throw VS1Error.invalidSecret
        }
        self.key = key
        self.context = context
        self.commitTag = try KeyCommitment.tag(for: key)
    }
}
