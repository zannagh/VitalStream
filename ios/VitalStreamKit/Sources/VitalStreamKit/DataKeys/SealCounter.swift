import Foundation

/// Counts the seals made with one data key, shared by every copy of the `DataKey` value that holds it. Random 96-bit
/// nonces stay far from collisions below the limit, the same `MaxSeals` as the server's.
final class SealCounter: @unchecked Sendable {
    private let lock = NSLock()
    private let limit: Int64
    private var count: Int64 = 0

    init(limit: Int64) {
        self.limit = limit
    }

    /// Counts one seal; throws `VS1Error.sealLimitReached` once the limit has been used up.
    func countSeal() throws {
        lock.lock()
        defer {
            lock.unlock()
        }
        guard count < limit else {
            throw VS1Error.sealLimitReached
        }
        count += 1
    }
}
