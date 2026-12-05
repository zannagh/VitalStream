import CoreLocation
import Foundation
import VitalStreamKit

/// The departure region, through `CLMonitor`. The monitor is opened only once a region was set on this iPhone
/// (`ContextSettings.regionSet`, kept across launches), so nothing new runs under Battery saver; then its events are read
/// from launch on, as a relaunch for a region exit needs, and clearing removes regions an earlier run set too.
@MainActor
final class DepartureRegionMonitor: DepartureRegionMonitoring {
    private static let name = "me.zannagh.vitalstream.departure"
    private static let identifier = "departure"

    /// Called when the phone left the region.
    var onExit: (@MainActor () -> Void)?
    private var monitor: CLMonitor?
    private var events: Task<Void, Never>?

    var mayHaveRegion: Bool {
        ContextSettings.regionSet || monitor != nil
    }

    /// Reads the events of a region an earlier run set.
    func resume() async {
        if ContextSettings.regionSet {
            _ = await opened()
        }
    }

    func set(_ region: DepartureRegion) async {
        let monitor = await opened()
        let center = CLLocationCoordinate2D(latitude: region.latitude, longitude: region.longitude)
        await monitor.add(
            CLMonitor.CircularGeographicCondition(center: center, radius: region.radius), identifier: Self.identifier,
            assuming: .satisfied)
        ContextSettings.regionSet = true
    }

    func clearAll() async {
        guard ContextSettings.regionSet || monitor != nil else {
            return
        }
        let monitor = await opened()
        for identifier in await monitor.identifiers {
            await monitor.remove(identifier)
        }
        // The monitor is let go once its event task has ended, or after two seconds if the events do not end on
        // cancellation, so stopping can never hang.
        if let events {
            events.cancel()
            await BoundedWait.end(of: events, within: .seconds(2))
        }
        events = nil
        self.monitor = nil
        ContextSettings.regionSet = false
    }

    private func opened() async -> CLMonitor {
        if let monitor {
            return monitor
        }
        let monitor = await CLMonitor(Self.name)
        self.monitor = monitor
        events = Task { [weak self] in
            do {
                for try await event in await monitor.events where event.state == .unsatisfied {
                    self?.onExit?()
                }
            } catch {
                // The monitor ended; the next set or launch opens it again.
            }
        }
        return monitor
    }
}
