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
    /// While set, live updates are refused, as iOS does in the background without Always authorization.
    var refusesLive = false
    var ticks: [Date?] = []
    var mayHaveRegion = false
    /// While set, a motion read waits until the test resumes `pending`.
    var suspends = false
    var pending: CheckedContinuation<Void, Never>?
    /// While set, clearing the regions never returns on its own, like a monitor whose events never end.
    var clearHangs = false
    var hung: CheckedContinuation<Void, Never>?

    func set(_ region: DepartureRegion) async {
        regions.append(region)
        mayHaveRegion = true
    }

    func clearAll() async {
        clears += 1
        if clearHangs {
            await withCheckedContinuation { hung = $0 }
        }
        mayHaveRegion = false
    }

    func samples(from start: Date, to end: Date) async -> [MotionSample] {
        motionReads += 1
        if suspends {
            await withCheckedContinuation { pending = $0 }
        }
        // As Core Motion may: only the activities that began within the time asked for.
        return history.filter { $0.start >= start && $0.start <= end }
    }

    func start(accuracy: TrackingAccuracy) -> Bool {
        started.append(accuracy)
        return !refusesLive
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
