import CoreLocation
import Foundation
import VitalStreamKit

/// The departure region monitor through `CLMonitor`. `DepartureRegionKeeper` opens it at most once per process: Core
/// Location asserts when a second monitor with the same name is created, and on a name that is not alphanumeric
/// (`RegionMonitorName`).
final class CLRegionMonitorHandle: RegionMonitorHandle {
    private let monitor: CLMonitor

    private init(monitor: CLMonitor) {
        self.monitor = monitor
    }

    static func open() async -> any RegionMonitorHandle {
        CLRegionMonitorHandle(monitor: await CLMonitor(RegionMonitorName.departure))
    }

    func add(_ region: DepartureRegion, identifier: String) async {
        let center = CLLocationCoordinate2D(latitude: region.latitude, longitude: region.longitude)
        await monitor.add(
            CLMonitor.CircularGeographicCondition(center: center, radius: region.radius),
            identifier: identifier,
            assuming: .satisfied)
    }

    func identifiers() async -> [String] {
        await monitor.identifiers
    }

    func remove(_ identifier: String) async {
        await monitor.remove(identifier)
    }

    func readExits(_ onExit: @escaping @MainActor @Sendable () -> Void) async {
        do {
            for try await event in await monitor.events where event.state == .unsatisfied {
                await onExit()
            }
        } catch {
            // The monitor's events ended; it is not opened again in this run, as a second one would assert.
        }
    }
}
