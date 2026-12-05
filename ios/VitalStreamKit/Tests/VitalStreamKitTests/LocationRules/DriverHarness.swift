import Foundation
@testable import VitalStreamKit

/// The driver with a fake clock, the owner's preset and the recording switch.
@MainActor
final class DriverHarness {
    var now = RulesHarness.start
    var preset = LocationPreset.batterySaver
    let recordingFlag = Locked(true)
    let defaults = UserDefaults(suiteName: "driver-\(UUID().uuidString)")!
    lazy var diagnostics = LocationDiagnosticsStore(defaults: defaults, isRecording: { [recordingFlag] in recordingFlag.withLock { $0 } })
    let fakes = DriverFakes()
    let log = MemoryContextLog()
    let store = MemoryRulesStore()
    lazy var driver = make()

    var recording: Bool {
        get { recordingFlag.withLock { $0 } }
        set { recordingFlag.withLock { $0 = newValue } }
    }

    func make() -> LocationRulesDriver {
        var calendar = Calendar(identifier: .gregorian)
        calendar.timeZone = TimeZone(identifier: "Europe/Berlin")!
        return LocationRulesDriver(
            log: log, providers: fakes.providers, store: store, calendar: calendar,
            settings: { [unowned self] in try! LocationRuleSettings(preset: self.preset) },
            isRecording: { [unowned self] in self.recording }, diagnostics: diagnostics, now: { [unowned self] in self.now })
    }

    func walking(for seconds: TimeInterval) {
        fakes.history = [MotionSample(kind: .walking, confidence: .high, start: now.addingTimeInterval(-seconds))]
    }

    var tracks: [ContextEvent] {
        log.events(of: ContextEvent.trackType, after: 0, limit: 100)
    }
}
