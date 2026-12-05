import Foundation

/// What the diagnostics row shows: the battery when the last session started and stopped, and the minutes iOS counted
/// at high accuracy (MetricKit). Numbers only, on this iPhone, never uploaded. Nothing is written while recording is
/// off, so a late callback cannot bring them back after they were erased.
public final class LocationDiagnosticsStore: @unchecked Sendable {
    private static let startKey = "contextSessionBatteryStart"
    private static let stopKey = "contextSessionBatteryStop"
    private static let metricKey = "contextMetricHighAccuracyMinutes"
    private static let metricDayKey = "contextMetricDay"

    private let defaults: UserDefaults
    private let isRecording: @Sendable () -> Bool

    public init(defaults: UserDefaults, isRecording: @escaping @Sendable () -> Bool) {
        self.defaults = defaults
        self.isRecording = isRecording
    }

    public var batteryAtStart: Double? {
        defaults.object(forKey: Self.startKey) as? Double
    }

    public var batteryAtStop: Double? {
        defaults.object(forKey: Self.stopKey) as? Double
    }

    /// Minutes at high accuracy in the last MetricKit report, and the end of the day it covers.
    public var metric: (minutes: Double, day: Date)? {
        guard let minutes = defaults.object(forKey: Self.metricKey) as? Double, let day = defaults.object(forKey: Self.metricDayKey) as? Date else {
            return nil
        }
        return (minutes, day)
    }

    public func sessionStarted(battery: Double?) {
        guard isRecording() else {
            return
        }
        defaults.set(battery, forKey: Self.startKey)
        defaults.removeObject(forKey: Self.stopKey)
    }

    public func sessionStopped(battery: Double?) {
        guard isRecording() else {
            return
        }
        defaults.set(battery, forKey: Self.stopKey)
    }

    public func recordMetric(minutes: Double, day: Date) {
        guard isRecording() else {
            return
        }
        defaults.set(minutes, forKey: Self.metricKey)
        defaults.set(day, forKey: Self.metricDayKey)
    }

    public func forget() {
        [Self.startKey, Self.stopKey, Self.metricKey, Self.metricDayKey].forEach(defaults.removeObject)
    }
}
