import Foundation
@testable import VitalStreamKit

/// A region monitor in memory: its regions, and exits the test sends while its events are read.
final class FakeRegionMonitor: RegionMonitorHandle, @unchecked Sendable {
    private let regions = Locked<[String: DepartureRegion]>([:])
    private let exit = Locked<(@MainActor @Sendable () -> Void)?>(nil)

    var current: [String: DepartureRegion] {
        regions.withLock { $0 }
    }

    var isRead: Bool {
        exit.withLock { $0 } != nil
    }

    func add(_ region: DepartureRegion, identifier: String) async {
        regions.withLock { $0[identifier] = region }
    }

    func identifiers() async -> [String] {
        regions.withLock { Array($0.keys) }
    }

    func remove(_ identifier: String) async {
        regions.withLock { $0[identifier] = nil }
    }

    func readExits(_ onExit: @escaping @MainActor @Sendable () -> Void) async {
        exit.withLock { $0 = onExit }
        // Read until the test ends, as CLMonitor's events do.
        await withCheckedContinuation { (_: CheckedContinuation<Void, Never>) in }
    }

    @MainActor func leave() {
        exit.withLock { $0 }?()
    }
}
