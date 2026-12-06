import Foundation
import Testing
@testable import VitalStreamKit

/// The departure monitor is created at most once per process: a second `CLMonitor` with the same name asserts.
@MainActor
@Suite(.timeLimit(.minutes(1)))
struct DepartureRegionKeeperTests {
    private let here = DepartureRegion(around: LocationFix(latitude: 48.1, longitude: 11.5))
    private let flag = Locked(false)

    private func keeper(_ factory: FakeRegionMonitorFactory) -> DepartureRegionKeeper {
        let flag = self.flag
        return DepartureRegionKeeper(
            open: { await factory.open() },
            isSet: { flag.withLock { $0 } },
            storeSet: { value in flag.withLock { $0 = value } })
    }

    @Test func overlappingWakes_WhileTheMonitorOpens_CreateItOnce() async {
        flag.withLock { $0 = true }
        let factory = FakeRegionMonitorFactory(holds: true)
        let keeper = keeper(factory)

        let launch = Task { await keeper.resume() }
        let first = Task { await keeper.set(here) }
        let second = Task { await keeper.set(here) }
        while !factory.isWaiting {
            await Task.yield()
        }
        for _ in 0..<20 {
            await Task.yield()
        }
        factory.release()
        await launch.value
        await first.value
        await second.value

        #expect(factory.creations == 1)
        #expect(factory.monitor.current == ["departure": here])
    }

    @Test func clearThenSet_KeepsTheOneMonitor() async {
        let factory = FakeRegionMonitorFactory()
        let keeper = keeper(factory)

        await keeper.set(here)
        await keeper.clearAll()
        #expect(factory.monitor.current.isEmpty)
        #expect(!keeper.mayHaveRegion)
        await keeper.set(here)

        #expect(factory.creations == 1)
        #expect(factory.monitor.current == ["departure": here])
        #expect(flag.withLock { $0 })
    }

    @Test func clearingWithoutARegion_OpensNoMonitor() async {
        let factory = FakeRegionMonitorFactory()
        let keeper = keeper(factory)

        await keeper.clearAll()
        await keeper.resume()

        #expect(factory.creations == 0)
    }

    @Test func clearingARegionAnEarlierRunSet_RemovesIt() async {
        flag.withLock { $0 = true }
        let factory = FakeRegionMonitorFactory()
        await factory.monitor.add(here, identifier: "departure")
        let keeper = keeper(factory)

        await keeper.clearAll()

        #expect(factory.monitor.current.isEmpty)
        #expect(!flag.withLock { $0 })
    }

    @Test func anExitAfterClearThenSet_IsReported() async {
        let factory = FakeRegionMonitorFactory()
        let keeper = keeper(factory)
        var exits = 0
        keeper.onExit = { exits += 1 }

        await keeper.set(here)
        await keeper.clearAll()
        await keeper.set(here)
        while !factory.monitor.isRead {
            await Task.yield()
        }
        factory.monitor.leave()

        #expect(exits == 1)
    }
}
