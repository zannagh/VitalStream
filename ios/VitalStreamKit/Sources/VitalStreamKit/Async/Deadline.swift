import Foundation

/// Bounds a wait. At the limit, or when the caller is cancelled, the caller goes on at once even if the work never
/// answers: the work is told to stop, and whatever it answers later is ignored.
///
/// The limit counts short ticks instead of the time of day: however long iOS suspends the app, that is one tick, so
/// work that was suspended too still has the rest of its time when the app wakes up.
public enum Deadline {
    /// Waits for one tick.
    public typealias Wait = @Sendable (Duration) async throws -> Void

    static let tick: Duration = .seconds(1)

    /// `start` begins the work, answers through the reply, and returns how to stop it.
    public static func run<Value: Sendable>(
        within limit: Duration,
        error: any Error,
        wait: @escaping Wait = { try await Task.sleep(for: $0) },
        start: (OneReply<Value>) -> @Sendable () -> Void
    ) async throws -> Value {
        try Task.checkCancellation()
        let reply = OneReply<Value>()
        let stop = start(reply)
        let timer = Task {
            do {
                try await activeTime(limit, wait: wait)
            } catch {
                return
            }
            if reply.finish(.failure(error)) {
                stop()
            }
        }
        defer {
            timer.cancel()
        }
        return try await withTaskCancellationHandler {
            try await reply.value()
        } onCancel: {
            if reply.finish(.failure(CancellationError())) {
                stop()
            }
        }
    }

    /// An async operation, in a task of its own that is cancelled at the limit. HealthKit's async queries stop their
    /// query when their task is cancelled.
    public static func run<Value: Sendable>(
        within limit: Duration,
        error: any Error,
        wait: @escaping Wait = { try await Task.sleep(for: $0) },
        operation: @escaping @Sendable () async throws -> Value
    ) async throws -> Value {
        try await run(within: limit, error: error, wait: wait, start: { (reply: OneReply<Value>) in
            let task = Task {
                do {
                    reply.finish(.success(try await operation()))
                } catch {
                    reply.finish(.failure(error))
                }
            }
            return { task.cancel() }
        })
    }

    /// Returns after `limit` of time in which the app ran.
    static func activeTime(_ limit: Duration, wait: Wait) async throws {
        var left = limit
        while left > .zero {
            try Task.checkCancellation()
            try await wait(min(tick, left))
            left -= tick
        }
    }

    /// Waits for `operation` up to `limit`, then goes on without it.
    public static func atMost(
        _ limit: Duration,
        wait: @escaping Wait = { try await Task.sleep(for: $0) },
        operation: @escaping @Sendable () async -> Void
    ) async {
        try? await run(within: limit, error: CancellationError(), wait: wait, operation: operation)
    }
}
