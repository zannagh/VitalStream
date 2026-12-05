import Foundation
@testable import VitalStreamKit

/// Providers that remember what they were asked, for `LocationRulesDriver`.
@MainActor
final class DriverFakes: DepartureRegionMonitoring, MotionActivityReading, LiveLocationUpdating, LocationRulesTicking {
    var regions: [DepartureRegion] = []
    var clears = 0
    var history: [MotionSample] = []
    var motionReads = 0
    var started: [TrackingAccuracy] = []
    var stops = 0
    var ticks: [Date?] = []

    func set(_ region: DepartureRegion) async {
        regions.append(region)
    }

    func clearAll() async {
        clears += 1
    }

    func samples(from start: Date, to end: Date) async -> [MotionSample] {
        motionReads += 1
        return history.filter { $0.start <= end }
    }

    func start(accuracy: TrackingAccuracy) {
        started.append(accuracy)
    }

    func stop() {
        stops += 1
    }

    func schedule(at date: Date?) {
        ticks.append(date)
    }

    var providers: LocationRulesProviders {
        LocationRulesProviders(regions: self, motion: self, live: self, ticks: self)
    }
}
