@testable import VitalStreamKit

final class StubScheduler: BackgroundTaskSubmitting {
    private let log = Locked<[BackgroundSyncRequest]>([])

    var requests: [BackgroundSyncRequest] {
        log.withLock { $0 }
    }

    func submit(_ request: BackgroundSyncRequest) throws {
        log.withLock { $0.append(request) }
    }
}
