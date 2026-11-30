import BackgroundTasks

/// One running system task, completed exactly once: when the sync ends or when the time runs out.
@MainActor
final class RunningBackgroundTask {
    private let task: BGTask
    private var isDone = false

    init(_ task: BGTask) {
        self.task = task
    }

    func onExpiry(_ expire: @escaping @MainActor () -> Void) {
        task.expirationHandler = { @Sendable [weak self] in
            Task { @MainActor in
                expire()
                self?.complete(false)
            }
        }
    }

    func complete(_ success: Bool) {
        guard !isDone else {
            return
        }
        isDone = true
        task.setTaskCompleted(success: success)
    }
}
