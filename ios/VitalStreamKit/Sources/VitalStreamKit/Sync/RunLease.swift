import Foundation

/// Which run may save. A run the watchdog gave up on may still wake up later: once a newer one began, it neither saves
/// nor sends, and no longer changes what the newer run shows (its step, its progress, its notes).
final class RunLease: @unchecked Sendable {
    private let lock = NSLock()
    private var holder = UUID()

    func begin() -> UUID {
        lock.withLock {
            holder = UUID()
            return holder
        }
    }

    /// Runs `body` while no newer run can begin.
    func holding<Value>(_ token: UUID, _ body: () throws -> Value) throws -> Value {
        try lock.withLock {
            guard token == holder else {
                throw CancellationError()
            }
            return try body()
        }
    }

    /// Runs `body` unless a newer run began.
    func ifHolding(_ token: UUID, _ body: () -> Void) {
        try? holding(token, body)
    }

    /// For a change outside any run.
    func exclusively<Value>(_ body: () throws -> Value) rethrows -> Value {
        try lock.withLock(body)
    }
}
