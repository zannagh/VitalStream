import Foundation
import Network
import Observation

/// Tells the status screen whether the iPhone has any network path at all (Wi-Fi, cellular or wired). It watches only
/// between `start` and `stop`, while the status is on screen.
@MainActor
@Observable
final class ConnectivityMonitor {
    private(set) var isOnline = true

    @ObservationIgnored private var watcher: NWPathMonitor?

    func start() {
        if watcher != nil {
            return
        }
        let watcher = NWPathMonitor()
        watcher.pathUpdateHandler = { [weak self] path in
            let satisfied = path.status == .satisfied
            Task { @MainActor in self?.isOnline = satisfied }
        }
        watcher.start(queue: DispatchQueue(label: "me.zannagh.vitalstream.connectivity"))
        self.watcher = watcher
    }

    func stop() {
        watcher?.cancel()
        watcher = nil
    }
}
