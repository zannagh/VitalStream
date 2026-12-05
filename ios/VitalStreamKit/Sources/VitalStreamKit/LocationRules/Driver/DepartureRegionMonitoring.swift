import Foundation

/// Sets and clears the one departure region (`CLMonitor` in the app).
@MainActor
public protocol DepartureRegionMonitoring: AnyObject {
    /// Whether a region may be set, by this run or an earlier one.
    var mayHaveRegion: Bool { get }
    func set(_ region: DepartureRegion) async
    /// Removes every region, also those an earlier run of the app set.
    func clearAll() async
}
