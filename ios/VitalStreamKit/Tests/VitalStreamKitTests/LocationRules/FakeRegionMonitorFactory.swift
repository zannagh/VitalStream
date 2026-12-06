import Foundation
import Testing
@testable import VitalStreamKit

/// Opens the one fake monitor, as `CLMonitor(name)` does, and fails the test when a second one is created, which on an
/// iPhone ends in Core Location's assertion. While `holds`, an opening waits until the test calls `release()`.
final class FakeRegionMonitorFactory: @unchecked Sendable {
    let monitor = FakeRegionMonitor()
    private let state = Locked<(creations: Int, holds: Bool, waiting: [CheckedContinuation<Void, Never>])>((0, false, []))

    init(holds: Bool = false) {
        state.withLock { $0.holds = holds }
    }

    var creations: Int {
        state.withLock { $0.creations }
    }

    var isWaiting: Bool {
        !state.withLock { $0.waiting }.isEmpty
    }

    func open() async -> any RegionMonitorHandle {
        let (count, holds) = state.withLock { state in
            state.creations += 1
            return (state.creations, state.holds)
        }
        if count > 1 {
            Issue.record("A second monitor with the same name was created")
        }
        if holds {
            await withCheckedContinuation { waiting in state.withLock { $0.waiting.append(waiting) } }
        }
        return monitor
    }

    func release() {
        state.withLock { state in
            state.holds = false
            state.waiting.forEach { $0.resume() }
            state.waiting = []
        }
    }
}
