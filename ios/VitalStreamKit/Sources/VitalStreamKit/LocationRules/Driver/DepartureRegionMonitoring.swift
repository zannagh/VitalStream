import Foundation

/// Sets and clears the one departure region (`CLMonitor` in the app).
@MainActor
public protocol DepartureRegionMonitoring: AnyObject {
    func set(_ region: DepartureRegion) async
    /// Removes every region, also those an earlier run of the app set.
    func clearAll() async
}
