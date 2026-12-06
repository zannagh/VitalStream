import Foundation
import VitalStreamKit

/// Departure regions switched off: opening a `CLMonitor` aborts the app on some devices, so no region is set and none
/// is opened. Sessions then start from significant changes and visit departures only.
@MainActor
final class NoDepartureRegions: DepartureRegionMonitoring {
    var mayHaveRegion: Bool { false }

    func set(_ region: DepartureRegion) async {}

    func clearAll() async {}
}
