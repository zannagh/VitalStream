import BackgroundTasks
import VitalStreamKit

/// `BGTaskScheduler`. iOS decides when, and whether, a task runs.
struct SystemBackgroundScheduler: BackgroundTaskSubmitting {
    func submit(_ request: BackgroundSyncRequest) throws {
        let task: BGTaskRequest
        switch request.kind {
        case .refresh:
            task = BGAppRefreshTaskRequest(identifier: request.kind.rawValue)
        case .processing:
            let processing = BGProcessingTaskRequest(identifier: request.kind.rawValue)
            processing.requiresNetworkConnectivity = request.requiresNetwork
            processing.requiresExternalPower = request.requiresPower
            task = processing
        }
        task.earliestBeginDate = request.earliest
        try BGTaskScheduler.shared.submit(task)
    }

    func cancelAll() {
        BGTaskScheduler.shared.cancelAllTaskRequests()
    }

    /// Must run before the app finishes launching.
    @MainActor
    static func register(_ background: BackgroundSync) {
        for kind in BackgroundSyncKind.allCases {
            BGTaskScheduler.shared.register(forTaskWithIdentifier: kind.rawValue, using: .main) { task in
                nonisolated(unsafe) let task = task
                MainActor.assumeIsolated {
                    start(RunningBackgroundTask(task), kind: kind, background: background)
                }
            }
        }
    }

    @MainActor
    private static func start(_ running: RunningBackgroundTask, kind: BackgroundSyncKind, background: BackgroundSync) {
        running.onExpiry {
            background.expire()
        }
        Task {
            running.complete(await background.run(kind))
        }
    }
}
