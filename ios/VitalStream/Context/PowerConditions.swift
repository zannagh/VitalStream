import Foundation
import UIKit
import VitalStreamKit

/// Low Power Mode, battery level and charging, and the thermal state, reported when any of them changes.
@MainActor
final class PowerConditions {
    var onChange: (@MainActor (PowerState) -> Void)?
    private var observers: [any NSObjectProtocol] = []

    var current: PowerState {
        let device = UIDevice.current
        let thermal: ThermalLevel = switch ProcessInfo.processInfo.thermalState {
        case .nominal: .nominal
        case .fair: .fair
        case .serious: .serious
        default: .critical
        }
        return PowerState(
            isLowPowerMode: ProcessInfo.processInfo.isLowPowerModeEnabled,
            batteryLevel: device.batteryLevel < 0 ? nil : Double(device.batteryLevel),
            isCharging: [.charging, .full].contains(device.batteryState),
            thermal: thermal)
    }

    func start() {
        guard observers.isEmpty else {
            return
        }
        UIDevice.current.isBatteryMonitoringEnabled = true
        let names: [Notification.Name] = [
            .NSProcessInfoPowerStateDidChange, ProcessInfo.thermalStateDidChangeNotification,
            UIDevice.batteryLevelDidChangeNotification, UIDevice.batteryStateDidChangeNotification,
        ]
        observers = names.map { name in
            NotificationCenter.default.addObserver(forName: name, object: nil, queue: .main) { [weak self] _ in
                Task { @MainActor in
                    guard let self else {
                        return
                    }
                    self.onChange?(self.current)
                }
            }
        }
    }

    func stop() {
        observers.forEach(NotificationCenter.default.removeObserver)
        observers = []
    }
}
