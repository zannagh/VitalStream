import Foundation
import VitalStreamKit

/// The "Upload over mobile data" choice. On this iPhone only, never uploaded.
enum MobileDataStore {
    private static let key = "mobileDataSetting"

    static var setting: MobileDataSetting {
        get {
            UserDefaults.standard.string(forKey: key).flatMap(MobileDataSetting.init(rawValue:)) ?? .standard
        }
        set {
            UserDefaults.standard.set(newValue.rawValue, forKey: key)
            apply()
        }
    }

    /// Tells the network layer: with Off, device requests never use mobile data, a hotspot or Low Data Mode.
    static func apply() {
        DeviceNetworkAccess.allowsMobileData = setting != .off
    }
}
