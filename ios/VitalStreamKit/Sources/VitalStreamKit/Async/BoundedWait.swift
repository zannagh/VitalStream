import Foundation

/// Waits for a task to end, but never longer than a limit: a task that does not end on cancellation cannot hold up
/// the caller. The waiting task stays behind until it ends, if ever.
public enum BoundedWait {
    /// True when `task` ended within `limit`.
    @discardableResult
    public static func end(of task: Task<Void, Never>, within limit: Duration) async -> Bool {
        let reply = OneReply<Bool>()
        Task {
            await task.value
            reply.finish(.success(true))
        }
        Task {
            try? await Task.sleep(for: limit)
            reply.finish(.success(false))
        }
        return (try? await reply.value()) ?? false
    }
}
