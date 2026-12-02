@testable import VitalStreamKit

final class StubScheduler: BackgroundTaskSubmitting {
    private let log = Locked<[BackgroundSyncRequest]>([])

    var requests: [BackgroundSyncRequest] {
        log.withLock { $0 }
    }

    private let cancels = Locked(0)

    var cancelled: Bool {
        cancels.withLock { $0 > 0 }
    }

    func cancelAll() {
        cancels.withLock { $0 += 1 }
    }

    func submit(_ request: BackgroundSyncRequest) throws {
        log.withLock { $0.append(request) }
    }
}
