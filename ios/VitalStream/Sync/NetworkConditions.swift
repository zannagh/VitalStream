import Foundation
import Network
import UIKit
import VitalStreamKit

/// What this iPhone's network and battery are doing, for the upload setting. Watches the network for the app's
/// lifetime and says when Wi-Fi or charging comes back, so a sync that waited can go on.
final class NetworkConditions: @unchecked Sendable {
    private let monitor = NWPathMonitor()
    private let lock = NSLock()
    private var path: NetworkSituation.Path = .unknown
    private var onImproved: (@Sendable () -> Void)?

    init() {
        monitor.pathUpdateHandler = { [weak self] path in
            self?.update(Self.classify(path))
        }
        monitor.start(queue: DispatchQueue(label: "me.zannagh.vitalstream.bulk-conditions"))
    }

    /// Called once when the network becomes unmetered or charging starts.
    func whenImproved(_ handler: @escaping @Sendable () -> Void) {
        lock.withLock { onImproved = handler }
        Task { @MainActor in
            UIDevice.current.isBatteryMonitoringEnabled = true
            NotificationCenter.default.addObserver(
                forName: UIDevice.batteryStateDidChangeNotification, object: nil, queue: .main
            ) { _ in
                MainActor.assumeIsolated {
                    if [.charging, .full].contains(UIDevice.current.batteryState) {
                        handler()
                    }
                }
            }
        }
    }

    func situation() async -> NetworkSituation {
        // Right after launch the system has not reported yet; wait a moment rather than guess.
        for _ in 0..<10 where lock.withLock({ path }) == .unknown {
            try? await Task.sleep(for: .milliseconds(100))
        }
        let charging = await MainActor.run {
            UIDevice.current.isBatteryMonitoringEnabled = true
            return [.charging, .full].contains(UIDevice.current.batteryState)
        }
        return NetworkSituation(path: lock.withLock { path }, isCharging: charging)
    }

    func permission(setting: MobileDataSetting) async -> UploadPermission {
        UploadPermission.evaluate(setting: setting, situation: await situation())
    }

    private func update(_ value: NetworkSituation.Path) {
        let handler: (@Sendable () -> Void)? = lock.withLock {
            let improved = path != .unmetered && value == .unmetered
            path = value
            return improved ? onImproved : nil
        }
        handler?()
    }

    static func classify(_ path: NWPath) -> NetworkSituation.Path {
        // A path that is not satisfied yet may be about to come up on mobile data: until it says, it counts as metered.
        guard path.status == .satisfied else {
            return .unknown
        }
        if path.isConstrained {
            return .lowData
        }
        return path.isExpensive ? .expensive : .unmetered
    }
}
