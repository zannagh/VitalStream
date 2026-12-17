@testable import VitalStreamKit

final class StubNotifier: SyncNotifying {
    let stops = Locked<[String]>([])

    func syncStopped(_ explanation: String) async {
        stops.withLock { $0.append(explanation) }
    }
}
