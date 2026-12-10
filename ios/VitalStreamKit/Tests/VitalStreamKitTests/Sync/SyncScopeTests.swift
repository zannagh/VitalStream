import Foundation
import Testing
@testable import VitalStreamKit

struct SyncScopeTests {
    private static let heart = "HKQuantityTypeIdentifierHeartRate"
    let fixture: SyncFixture

    init() throws {
        fixture = try SyncFixture()
    }

    private var lastCompleted: Date? {
        fixture.states.state.withLock { $0?.lastCompleted }
    }

    @Test func aRecentOnlySyncReadsNoHistoryAndDoesNotCountAsCompleted() async throws {
        let source = FakeHealthSource(
            [Self.heart: [([FakeHealthSource.sample()], [])]], recent: [Self.heart: [([FakeHealthSource.sample()], [])]])
        let engine = fixture.engine(source)
        #expect(try await engine.run(.recentOnly).uploaded == 1)
        #expect(source.historyQueries.isEmpty)
        #expect(!source.queries.isEmpty)
        #expect(lastCompleted == nil)
        // The history waits for the next full sync, which reads it and completes.
        #expect(try await engine.run(.full).uploaded == 1)
        #expect(source.historyQueries == [Self.heart, Self.heart])
        #expect(lastCompleted != nil)
    }

    @Test func aRecentOnlySyncRetriesNoDeferredSeries() async throws {
        let heartbeat = "HKDataTypeIdentifierHeartbeatSeries"
        let series = UUID()
        let source = FakeHealthSource([heartbeat: [([], [])], Self.heart: [([FakeHealthSource.sample()], [])]])
        source.deferring.withLock { $0[heartbeat] = [series] }
        source.retryAnswers.withLock { $0[series] = [.incomplete] }
        _ = try await fixture.engine(source).run(.full)
        fixture.advance(by: DeferredSeries.backoff(after: 0) + 1)
        _ = try await fixture.engine(source).run(.recentOnly)
        #expect(source.retryCalls.withLock { $0 }.isEmpty)
        _ = try await fixture.engine(source).run(.full)
        #expect(source.retryCalls.withLock { $0 } == [series])
    }
}
