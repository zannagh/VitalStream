import Foundation
@testable import VitalStreamKit

/// Drives the engine with a fake clock and synthetic points near null island.
struct RulesHarness {
    static let start = Date(timeIntervalSince1970: 1_780_050_000) // 28 May 2026, 12:20 in Berlin
    static let metersPerDegree = 111_320.0

    var engine: LocationRulesEngine
    var now: Date

    init(preset: LocationPreset = .balanced, timeZone: String = "Europe/Berlin", now: Date = Self.start) {
        var calendar = Calendar(identifier: .gregorian)
        calendar.timeZone = TimeZone(identifier: timeZone)!
        engine = LocationRulesEngine(calendar: calendar)
        self.now = now
        _ = send(.settings(try! LocationRuleSettings(preset: preset)))
    }

    var calendar: Calendar {
        engine.calendar
    }

    @discardableResult
    mutating func send(_ input: LocationRulesInput) -> LocationRulesDecision {
        engine.handle(input, at: now)
    }

    @discardableResult
    mutating func advance(_ seconds: TimeInterval) -> LocationRulesDecision {
        now = now.addingTimeInterval(seconds)
        return send(.tick)
    }

    /// Reports `kind` as under way now, as the app does before each check during a session.
    @discardableResult
    mutating func report(_ kind: MotionKind = .walking) -> LocationRulesDecision {
        send(.motion(MotionSample(kind: kind, confidence: .high, start: now)))
    }

    /// Wakes the app with `kind` under way for `seconds`.
    @discardableResult
    mutating func wake(
        moving kind: MotionKind = .walking,
        for seconds: TimeInterval,
        confidence: MotionConfidence = .high,
        fix: LocationFix? = Self.point(0, 0)
    ) -> LocationRulesDecision {
        let history = [
            MotionSample(kind: .stationary, confidence: .high, start: now.addingTimeInterval(-seconds - 600)),
            MotionSample(kind: kind, confidence: confidence, start: now.addingTimeInterval(-seconds)),
        ]
        return send(.wake(.significantChange, fix: fix, motionHistory: history))
    }

    /// A point `east` and `north` meters from (0.001, 0.002).
    static func point(_ east: Double, _ north: Double, accuracy: Double = 5, speed: Double = -1) -> LocationFix {
        LocationFix(
            latitude: 0.001 + north / metersPerDegree, longitude: 0.002 + east / metersPerDegree, accuracy: accuracy,
            speed: speed)
    }

    /// A moment in `calendar`'s zone.
    func date(_ year: Int, _ month: Int, _ day: Int, _ hour: Int, _ minute: Int = 0) -> Date {
        calendar.date(from: DateComponents(year: year, month: month, day: day, hour: hour, minute: minute))!
    }
}
