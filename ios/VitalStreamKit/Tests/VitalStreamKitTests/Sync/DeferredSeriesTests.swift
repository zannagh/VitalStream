import Foundation
import Testing
@testable import VitalStreamKit

/// A series Health keeps giving short is left out, retried on a schedule and never holds up the sync.
struct DeferredSeriesTests {
    private static let heartbeat = "HKDataTypeIdentifierHeartbeatSeries"
    private static let heart = "HKQuantityTypeIdentifierHeartRate"
    private static let steps = "HKQuantityTypeIdentifierStepCount"
    let fixture: SyncFixture

    init() throws {
        fixture = try SyncFixture()
    }

    private func source(deferring series: UUID) -> FakeHealthSource {
        let source = FakeHealthSource([
            Self.heartbeat: [([], [])],
            Self.heart: [([FakeHealthSource.sample(Self.heart)], [])],
            Self.steps: [([FakeHealthSource.sample(Self.steps)], [])],
        ])
        source.deferring.withLock { $0[Self.heartbeat] = [series] }
        return source
    }

    @Test func aSeriesLeftOutNeverStopsTheSyncOrAnyGroup() async throws {
        let series = UUID()
        let source = source(deferring: series)

        let report = try await fixture.engine(source).run()

        #expect(report.uploaded == 2)
        #expect(fixture.server.batches.map(\.group).sorted() == ["activity", "vitals"])
        let state = try #require(try fixture.states.load())
        #expect(state.deferredSeries.map(\.uuid) == [series] && state.deferredSeries.first?.type == Self.heartbeat)
        #expect(state.lastCompleted != nil)
        #expect(fixture.engine(source).deferredCount() == 1)
    }

    @Test func itIsNotReadAgainBeforeItsTimeThenWaitsLongerEachFailureAndIsDroppedWhenGone() async throws {
        let series = UUID()
        let source = source(deferring: series)
        source.retryAnswers.withLock { $0[series] = [.incomplete, .incomplete, .gone] }
        _ = try await fixture.engine(source).run()
        #expect(source.retryCalls.withLock { $0 }.isEmpty)

        fixture.advance(by: DeferredSeries.backoff(after: 0) + 1)
        _ = try await fixture.engine(source).run()
        var entry = try #require(try fixture.states.load()?.deferredSeries.first)
        #expect(source.retryCalls.withLock { $0.count } == 1 && entry.failures == 1)
        #expect(entry.retryAt.timeIntervalSince(FakeSyncServer.now) > DeferredSeries.backoff(after: 0))

        // Too early: not asked.
        fixture.advance(by: 60)
        _ = try await fixture.engine(source).run()
        #expect(source.retryCalls.withLock { $0.count } == 1)

        fixture.advance(by: DeferredSeries.backoff(after: 1) + 1)
        _ = try await fixture.engine(source).run()
        entry = try #require(try fixture.states.load()?.deferredSeries.first)
        #expect(entry.failures == 2)

        fixture.advance(by: DeferredSeries.backoff(after: 2) + 1)
        _ = try await fixture.engine(source).run()
        #expect(try fixture.states.load()?.deferredSeries.isEmpty == true)
    }

    @Test func aSeriesThatReadsWholeLaterIsUploadedAndForgotten() async throws {
        let series = UUID()
        let source = source(deferring: series)
        fixture.change { _ in }
        let info = SeriesInfo(
            uuid: series, start: Date(timeIntervalSince1970: 1_800_000_000), end: Date(timeIntervalSince1970: 1_800_000_600),
            count: 3, sourceName: nil, sourceBundleId: "test.source", metadata: nil)
        let records = SeriesMapper.records(info, as: Self.heartbeat, kind: .heartbeat, points: [[0, 0], [1, 0], [2, 0]])
        source.retryAnswers.withLock { $0[series] = [.records(records)] }
        _ = try await fixture.engine(source).run()
        let before = fixture.server.batches.flatMap(\.samples).count

        fixture.advance(by: DeferredSeries.backoff(after: 0) + 1)
        let report = try await fixture.engine(source).run()

        #expect(report.uploaded >= records.count)
        #expect(fixture.server.batches.flatMap(\.samples).count == before + records.count)
        #expect(try fixture.states.load()?.deferredSeries.isEmpty == true)
    }

    @Test func atMostAFewDeferredSeriesAreReadPerSyncAndTheBackoffIsCapped() async throws {
        #expect(DeferredSeries.backoff(after: 0) == 900)
        #expect(DeferredSeries.backoff(after: 1) == 1_800)
        #expect(DeferredSeries.backoff(after: 50) == 24 * 3600)

        let many = (0..<8).map { _ in UUID() }
        var state = SyncState(deviceId: fixture.record.deviceId, now: FakeSyncServer.now)
        state.deferSeries(many, of: Self.heartbeat, now: FakeSyncServer.now.addingTimeInterval(-10_000))
        try fixture.states.save(state)
        let source = FakeHealthSource([Self.heartbeat: [([], [])], Self.heart: [([FakeHealthSource.sample(Self.heart)], [])]])

        _ = try await fixture.engine(source).run()

        #expect(source.retryCalls.withLock { $0.count } == SyncEngine.deferredPerRun)
    }

    @MainActor
    @Test func diagnosticsShowHowManySeriesWait() {
        var state = SyncState(deviceId: UUID(), now: Date())
        state.deferSeries([UUID(), UUID()], of: Self.heartbeat, now: Date())
        let model = SyncDiagnosticsModel(
            types: [], inventory: FakeInventory(counts: [:], asked: []), state: { state }, progress: { [:] })

        model.refresh()

        #expect(model.waitingSeries == 2)
    }
}
