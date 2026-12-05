import Foundation
import Testing
@testable import VitalStreamKit

/// A monitor whose event task never ends on cancellation cannot hold up stopping.
struct BoundedWaitTests {
    @Test func anEventTaskThatNeverEnds_IsWaitedForOnlyUntilTheLimit() async {
        // Parked until the test ends; cancelling it does not end it.
        let parked = Locked<CheckedContinuation<Void, Never>?>(nil)
        let stuck = Task {
            await withCheckedContinuation { waiting in parked.withLock { $0 = waiting } }
        }
        while parked.withLock({ $0 }) == nil {
            await Task.yield()
        }
        stuck.cancel()
        let start = ContinuousClock.now

        let ended = await BoundedWait.end(of: stuck, within: .milliseconds(50))

        #expect(!ended)
        #expect(ContinuousClock.now - start < .seconds(5))
        parked.withLock { $0 }?.resume()
    }

    @Test func aTaskThatEnds_IsWaitedFor() async {
        let quick = Task {}

        #expect(await BoundedWait.end(of: quick, within: .seconds(5)))
    }
}
