import Foundation
import Network
import UIKit

/// Whether a large upload (a re-scan's history) may run now: on a network that is neither expensive (cellular,
/// a hotspot) nor constrained (Low Data Mode), or while the iPhone charges. Watches the network for the app's lifetime.
final class BulkUploadConditions: @unchecked Sendable {
    private let monitor = NWPathMonitor()
    private let lock = NSLock()
    private var isInexpensive = false

    init() {
        monitor.pathUpdateHandler = { [weak self] path in
            self?.update(path.status == .satisfied && !path.isExpensive && !path.isConstrained)
        }
        monitor.start(queue: DispatchQueue(label: "me.zannagh.vitalstream.bulk-conditions"))
    }

    func allowed() async -> Bool {
        if lock.withLock({ isInexpensive }) {
            return true
        }
        return await MainActor.run {
            UIDevice.current.isBatteryMonitoringEnabled = true
            return [.charging, .full].contains(UIDevice.current.batteryState)
        }
    }

    private func update(_ value: Bool) {
        lock.withLock { isInexpensive = value }
    }
}
