import Foundation
import UIKit

/// What the diagnostics row shows: the battery when the last session started and stopped, and the minutes iOS counted
/// at high accuracy (MetricKit). Numbers only, on this iPhone, never uploaded; erased when recording is turned off.
enum LocationDiagnostics {
    private static let startKey = "contextSessionBatteryStart"
    private static let stopKey = "contextSessionBatteryStop"
    private static let metricKey = "contextMetricHighAccuracyMinutes"
    private static let metricDayKey = "contextMetricDay"

    static var batteryAtStart: Double? {
        UserDefaults.standard.object(forKey: startKey) as? Double
    }

    static var batteryAtStop: Double? {
        UserDefaults.standard.object(forKey: stopKey) as? Double
    }

    /// Minutes at high accuracy in the last MetricKit report, and the day it covers.
    static var metric: (minutes: Double, day: Date)? {
        guard let minutes = UserDefaults.standard.object(forKey: metricKey) as? Double,
              let day = UserDefaults.standard.object(forKey: metricDayKey) as? Date else {
            return nil
        }
        return (minutes, day)
    }

    @MainActor
    static func sessionStarted() {
        UserDefaults.standard.set(battery, forKey: startKey)
        UserDefaults.standard.removeObject(forKey: stopKey)
    }

    @MainActor
    static func sessionStopped() {
        UserDefaults.standard.set(battery, forKey: stopKey)
    }

    static func recordMetric(minutes: Double, day: Date) {
        UserDefaults.standard.set(minutes, forKey: metricKey)
        UserDefaults.standard.set(day, forKey: metricDayKey)
    }

    static func forget() {
        [startKey, stopKey, metricKey, metricDayKey].forEach(UserDefaults.standard.removeObject)
    }

    @MainActor
    private static var battery: Double? {
        UIDevice.current.batteryLevel < 0 ? nil : Double(UIDevice.current.batteryLevel)
    }
}
