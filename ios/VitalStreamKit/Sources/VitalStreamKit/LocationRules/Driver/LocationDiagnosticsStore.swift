import Foundation

/// What the diagnostics row shows: when the last session started and stopped and the battery then, what the last wake
/// decided (`LastSessionCheck`), and the minutes iOS counted at high accuracy (MetricKit). Numbers only, on this iPhone, never uploaded. Nothing is written while recording is
/// off, so a late callback cannot bring them back after they were erased.
public final class LocationDiagnosticsStore: @unchecked Sendable {
    private static let startKey = "contextSessionBatteryStart"
    private static let stopKey = "contextSessionBatteryStop"
    private static let metricKey = "contextMetricHighAccuracyMinutes"
    private static let metricDayKey = "contextMetricDay"
    private static let startTimeKey = "contextSessionStartTime"
    private static let stopTimeKey = "contextSessionStopTime"
    private static let checkKey = "contextSessionLastCheck"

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

    /// When the last session started and stopped; no stop while it runs.
    public var sessionStart: Date? {
        defaults.object(forKey: Self.startTimeKey) as? Date
    }

    public var sessionStop: Date? {
        defaults.object(forKey: Self.stopTimeKey) as? Date
    }

    /// The last wake and what it decided about a session.
    public var lastCheck: LastSessionCheck? {
        defaults.data(forKey: Self.checkKey).flatMap { try? JSONDecoder().decode(LastSessionCheck.self, from: $0) }
    }

    /// Minutes at high accuracy in the last MetricKit report, and the end of the day it covers.
    public var metric: (minutes: Double, day: Date)? {
        guard let minutes = defaults.object(forKey: Self.metricKey) as? Double, let day = defaults.object(forKey: Self.metricDayKey) as? Date else {
            return nil
        }
        return (minutes, day)
    }

    public func sessionStarted(battery: Double?, at time: Date = Date()) {
        guard isRecording() else {
            return
        }
        defaults.set(battery, forKey: Self.startKey)
        defaults.set(time, forKey: Self.startTimeKey)
        defaults.removeObject(forKey: Self.stopKey)
        defaults.removeObject(forKey: Self.stopTimeKey)
    }

    public func sessionStopped(battery: Double?, at time: Date = Date()) {
        guard isRecording() else {
            return
        }
        defaults.set(battery, forKey: Self.stopKey)
        defaults.set(time, forKey: Self.stopTimeKey)
    }

    public func noteCheck(_ check: LastSessionCheck) {
        guard isRecording(), let data = try? JSONEncoder().encode(check) else {
            return
        }
        defaults.set(data, forKey: Self.checkKey)
    }

    public func recordMetric(minutes: Double, day: Date) {
        guard isRecording() else {
            return
        }
        defaults.set(minutes, forKey: Self.metricKey)
        defaults.set(day, forKey: Self.metricDayKey)
    }

    public func forget() {
        [Self.startKey, Self.stopKey, Self.metricKey, Self.metricDayKey, Self.startTimeKey, Self.stopTimeKey, Self.checkKey]
            .forEach(defaults.removeObject)
    }
}
