import Foundation

/// The departure region on one monitor. The monitor is opened only once a region was set on this iPhone (`isSet`, kept
/// across launches), so nothing new runs under Battery saver; then its events are read from launch on, as a relaunch
/// for a region exit needs. It is opened at most once per process, also when callers overlap while it opens, and never
/// let go: clearing removes its regions, those an earlier run set too, and keeps the monitor.
@MainActor
public final class DepartureRegionKeeper: DepartureRegionMonitoring {
    private static let identifier = "departure"

    /// Called when the phone left the region.
    public var onExit: (@MainActor () -> Void)?
    private let open: @Sendable () async -> any RegionMonitorHandle
    private let isSet: @MainActor () -> Bool
    private let storeSet: @MainActor (Bool) -> Void
    private var opening: Task<any RegionMonitorHandle, Never>?
    private var events: Task<Void, Never>?
    private var setThisRun = false

    /// `open` creates the monitor; `isSet` and `storeSet` keep whether a region may be set, across launches.
    public init(
        open: @escaping @Sendable () async -> any RegionMonitorHandle,
        isSet: @escaping @MainActor () -> Bool,
        storeSet: @escaping @MainActor (Bool) -> Void
    ) {
        self.open = open
        self.isSet = isSet
        self.storeSet = storeSet
    }

    public var mayHaveRegion: Bool {
        isSet() || setThisRun
    }

    /// Reads the events of a region an earlier run set.
    public func resume() async {
        if isSet() {
            _ = await opened()
        }
    }

    public func set(_ region: DepartureRegion) async {
        setThisRun = true
        let monitor = await opened()
        await monitor.add(region, identifier: Self.identifier)
        storeSet(true)
    }

    public func clearAll() async {
        guard mayHaveRegion else {
            return
        }
        let monitor = await opened()
        for identifier in await monitor.identifiers() {
            await monitor.remove(identifier)
        }
        setThisRun = false
        storeSet(false)
    }

    // The first caller creates the monitor; every other caller, also one that comes while it is being created, awaits
    // that same creation.
    private func opened() async -> any RegionMonitorHandle {
        if let opening {
            return await opening.value
        }
        let open = self.open
        let creation = Task { await open() }
        opening = creation
        let monitor = await creation.value
        events = Task { [weak self] in
            await monitor.readExits { self?.onExit?() }
        }
        return monitor
    }
}
