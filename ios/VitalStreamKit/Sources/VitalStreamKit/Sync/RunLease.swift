import Foundation

/// Which run may save. A run the watchdog gave up on may still wake up later: once a newer one began, it neither saves
/// nor sends, and no longer changes what the newer run shows (its step, its progress, its notes).
final class RunLease: @unchecked Sendable {
    private let lock = NSLock()
    private var holder = UUID()

    private var clears = 0

    /// How often pauses were ended by hand since the app started.
    var pauseClears: Int {
        lock.withLock { clears }
    }

    /// Counts one such request and runs `body`, which takes the pauses off the saved state.
    func clearingPauses(_ body: () -> Void) {
        lock.withLock {
            clears += 1
            body()
        }
    }

    /// As `holding`; `body` learns whether pauses were ended since the count was `seen`.
    func holding<Value>(_ token: UUID, pausesClearedSince seen: Int, _ body: (Bool) throws -> Value) throws -> Value {
        try holding(token) { try body(clears != seen) }
    }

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
