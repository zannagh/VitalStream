import Foundation
import Testing
@testable import VitalStreamKit

/// Waits that must end: a query that never calls back, calls back twice, or is cancelled.
struct DeadlineTests {
    private func never(_ duration: Duration) async throws {
        try await Task.sleep(for: .seconds(3600))
    }

    @Test func aQueryThatNeverCallsBackIsStoppedAtTheLimit() async {
        let stopped = Locked(0)
        await #expect(throws: SyncStop.healthTimedOut) {
            let _: Int = try await Deadline.run(
                within: .seconds(60), error: SyncStop.healthTimedOut, wait: { _ in },
                start: { _ in { stopped.withLock { $0 += 1 } } })
        }
        #expect(stopped.withLock { $0 } == 1)
    }

    @Test func aSecondCallbackIsIgnored() async throws {
        let value: Int = try await Deadline.run(
            within: .seconds(60), error: SyncStop.healthTimedOut, wait: never,
            start: { reply in
                #expect(reply.finish(.success(1)))
                #expect(!reply.finish(.success(2)))
                #expect(!reply.finish(.failure(SyncStop.healthLocked)))
                return {}
            })
        #expect(value == 1)
    }

    @Test func aCallbackAfterTheLimitIsIgnored() async {
        let kept = Locked<OneReply<Int>?>(nil)
        await #expect(throws: SyncStop.healthTimedOut) {
            let _: Int = try await Deadline.run(
                within: .seconds(60), error: SyncStop.healthTimedOut, wait: { _ in },
                start: { reply in
                    kept.withLock { $0 = reply }
                    return {}
                })
        }
        #expect(kept.withLock { $0 }?.finish(.success(1)) == false)
    }

    @Test func callbacksFromManyThreadsAnswerOnce() async throws {
        let first = Locked(0)
        _ = try await Deadline.run(
            within: .seconds(60), error: SyncStop.healthTimedOut, wait: never,
            start: { (reply: OneReply<Int>) in
                DispatchQueue.concurrentPerform(iterations: 50) { index in
                    if reply.finish(.success(index)) {
                        first.withLock { $0 += 1 }
                    }
                }
                return {}
            })
        #expect(first.withLock { $0 } == 1)
    }

    @Test func cancellingEndsAWaitThatIgnoresIt() async {
        let started = Locked(false)
        let stopped = Locked(false)
        let task = Task {
            let _: Int = try await Deadline.run(
                within: .seconds(60), error: SyncStop.healthTimedOut, wait: never,
                start: { _ in
                    started.withLock { $0 = true }
                    return { stopped.withLock { $0 = true } }
                })
        }
        while !started.withLock({ $0 }) {
            await Task.yield()
        }
        task.cancel()
        await #expect(throws: CancellationError.self) { try await task.value }
        #expect(stopped.withLock { $0 })
    }

    @Test func aSeriesThatTimesOutIsNotReadAgainAtOnce() async {
        let reads = Locked(0)
        await #expect(throws: SyncStop.healthTimedOut) {
            _ = try await SeriesLoader.load(count: 10, cap: 100, pause: .zero) {
                reads.withLock { $0 += 1 }
                throw SyncStop.healthTimedOut
            }
        }
        #expect(reads.withLock { $0 } == 1)
    }

    @Test func requestsHaveALimit() {
        let configuration = APISession.configuration()
        #expect(configuration.timeoutIntervalForRequest == 60)
        #expect(configuration.timeoutIntervalForResource == APISession.resourceLimit)
        #expect(!configuration.waitsForConnectivity)
    }

    @Test func anUploadsLimitGrowsWithItsSize() {
        #expect(APISession.limit(forBody: 0) == .seconds(130))
        #expect(APISession.limit(forBody: 10_000) == .seconds(130))
        // A full batch on a connection of 5 KB per second.
        #expect(APISession.limit(forBody: 1_500_000) > .seconds(300))
        #expect(APISession.limit(forBody: 1_500_000) < .seconds(APISession.resourceLimit))
    }

    /// Being suspended ends one wait late; it must not use up the whole limit.
    @Test(.timeLimit(.minutes(1))) func aReadThatWasSuspendedStillHasTimeWhenTheAppWakes() async throws {
        let ticks = Locked(0)
        let reading = Locked<OneReply<Int>?>(nil)
        let value: Int = try await Deadline.run(
            within: .seconds(60), error: SyncStop.healthTimedOut,
            wait: { _ in
                // The first wait is over: the app was suspended for long and woke up. Health answers after that.
                if ticks.withLock({ $0 += 1; return $0 }) == 2 {
                    reading.withLock { $0 }?.finish(.success(1))
                    try await Task.sleep(for: .seconds(3600))
                }
            },
            start: { reply in
                reading.withLock { $0 = reply }
                return {}
            })
        #expect(value == 1)
    }

    @Test func theTicksAddUpToTheLimit() async throws {
        let waited = Locked<[Duration]>([])
        try await Deadline.activeTime(.milliseconds(2500)) { tick in waited.withLock { $0.append(tick) } }
        #expect(waited.withLock { $0 } == [.seconds(1), .seconds(1), .milliseconds(500)])
    }
}
