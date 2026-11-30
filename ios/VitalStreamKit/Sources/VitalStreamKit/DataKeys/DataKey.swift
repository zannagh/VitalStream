import CryptoKit
import Foundation

/// An opened or new data key (DEK) with the context it is bound to and its commitment tag. The key stays inside a
/// CryptoKit `SymmetricKey`. Seals are counted per key: every copy of this value shares one counter, and opening the
/// same sealed key again gives a new value with a fresh count (as on the server, the cap holds while one uploader seals
/// its own batch).
public struct DataKey: Sendable {
    public static let size = 32
    /// The most payloads one data key may seal, the server's `DataKey.MaxSeals`.
    public static let maxSeals: Int64 = 1 << 20

    let key: SymmetricKey
    public let context: DataKeyContext
    public let commitTag: Data
    private let seals: SealCounter

    /// Wraps `key` after computing its commitment tag. Internal, as on the server: data keys come only from
    /// `DataKeySealer`, so re-wrapping a key cannot start a fresh seal count.
    init(key: SymmetricKey, context: DataKeyContext) throws {
        try self.init(key: key, context: context, sealLimit: Self.maxSeals)
    }

    /// Tests use a small limit to reach it quickly.
    init(key: SymmetricKey, context: DataKeyContext, sealLimit: Int64) throws {
        guard key.bitCount == Self.size * 8 else {
            throw VS1Error.invalidSecret
        }
        self.key = key
        self.context = context
        self.commitTag = try KeyCommitment.tag(for: key)
        self.seals = SealCounter(limit: sealLimit)
    }

    /// Counts one seal; throws `VS1Error.sealLimitReached` past `maxSeals`.
    func countSeal() throws {
        try seals.countSeal()
    }
}
