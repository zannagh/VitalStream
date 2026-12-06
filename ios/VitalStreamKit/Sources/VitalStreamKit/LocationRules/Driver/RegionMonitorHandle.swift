import Foundation

/// One opened region monitor (`CLMonitor` in the app). Only one may exist per name in a process: Core Location
/// asserts when a second one with the same name is created.
public protocol RegionMonitorHandle: AnyObject, Sendable {
    func add(_ region: DepartureRegion, identifier: String) async
    func identifiers() async -> [String]
    func remove(_ identifier: String) async
    /// Calls `onExit` each time the phone left a region, until the monitor's events end.
    func readExits(_ onExit: @escaping @MainActor @Sendable () -> Void) async
}
