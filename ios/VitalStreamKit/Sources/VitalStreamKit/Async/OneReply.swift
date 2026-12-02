import Foundation

/// One answer, delivered exactly once. The first `finish` counts and every later one is ignored, so a callback that
/// fires twice, or after a timeout, cannot resume a continuation again.
public final class OneReply<Value: Sendable>: @unchecked Sendable {
    private let lock = NSLock()
    private var result: Result<Value, any Error>?
    private var continuation: CheckedContinuation<Value, any Error>?

    public init() {}

    /// Returns whether this was the first answer.
    @discardableResult
    public func finish(_ value: Result<Value, any Error>) -> Bool {
        lock.lock()
        guard result == nil else {
            lock.unlock()
            return false
        }
        result = value
        let waiting = continuation
        continuation = nil
        lock.unlock()
        waiting?.resume(with: value)
        return true
    }

    /// Waits for the answer. Call once.
    func value() async throws -> Value {
        try await withCheckedThrowingContinuation { waiting in
            lock.lock()
            guard let result else {
                continuation = waiting
                lock.unlock()
                return
            }
            lock.unlock()
            waiting.resume(with: result)
        }
    }
}
