import Foundation
@testable import VitalStreamKit

/// The driver with a fake clock, the owner's preset and the recording switch.
@MainActor
final class DriverHarness {
    var now = RulesHarness.start
    var preset = LocationPreset.batterySaver
    var recording = true
    let fakes = DriverFakes()
    let log = MemoryContextLog()
    let store = MemoryRulesStore()
    lazy var driver = make()

    func make() -> LocationRulesDriver {
        var calendar = Calendar(identifier: .gregorian)
        calendar.timeZone = TimeZone(identifier: "Europe/Berlin")!
        return LocationRulesDriver(
            log: log, providers: fakes.providers, store: store, calendar: calendar,
            settings: { [unowned self] in try! LocationRuleSettings(preset: self.preset) },
            isRecording: { [unowned self] in self.recording }, now: { [unowned self] in self.now })
    }

    func walking(for seconds: TimeInterval) {
        fakes.history = [MotionSample(kind: .walking, confidence: .high, start: now.addingTimeInterval(-seconds))]
    }

    var tracks: [ContextEvent] {
        log.events(of: ContextEvent.trackType, after: 0, limit: 100)
    }
}
