import Foundation
import HealthKit
import Testing
@testable import VitalStreamKit

/// Heartbeat series and workout routes: one summary record, then the points in bounded chunks. Synthetic points only.
struct SeriesTests {
    private static let heartbeat = "HKDataTypeIdentifierHeartbeatSeries"
    private static let route = "HKWorkoutRouteTypeIdentifier"
    private static let start = Date(timeIntervalSince1970: 1_800_000_000)

    private static func info(count: Int, seconds: Double = 600) -> SeriesInfo {
        SeriesInfo(
            uuid: UUID(), start: start, end: start.addingTimeInterval(seconds), count: count,
            sourceName: "Synthetic", sourceBundleId: "test.source", metadata: nil)
    }

    private static func beats(_ count: Int) -> [[Double]] {
        (0..<count).map { [Double($0) * 0.8, $0 == 5 ? 1 : 0] }
    }

    private static func fixes(_ count: Int) -> [[Double]] {
        (0..<count).map { [Double($0), 52.1234567 + Double($0) * 1e-5, 13.7654321, 34.5, 4.2] }
    }

    @Test func aSeriesIsOneSummaryAndItsPointsInChunks() throws {
        let series = Self.info(count: 2_300)
        let records = SeriesMapper.records(series, as: Self.heartbeat, kind: .heartbeat, points: Self.beats(2_300))

        #expect(records.count == 4)
        let summary = records[0]
        #expect(summary.uuid == series.uuid && summary.type == Self.heartbeat)
        #expect(summary.payload.kind == .series)
        #expect(summary.payload.series == SeriesSummary(count: 2_300, chunks: 3))
        let chunks = records.dropFirst()
        #expect(chunks.allSatisfy { $0.payload.kind == .seriesChunk && $0.type == Self.heartbeat })
        #expect(chunks.compactMap { $0.payload.chunk?.points.count } == [1_000, 1_000, 300])
        #expect(chunks.compactMap { $0.payload.chunk?.index } == [0, 1, 2])
        #expect(chunks.allSatisfy { $0.payload.chunk?.series == series.uuid })
        #expect(Set(records.map(\.uuid)).count == 4)
    }

    @Test func chunkIdsAreFixedByTheSeriesAndTheIndex() {
        let series = UUID()
        #expect(SeriesChunkID.make(series: series, index: 3) == SeriesChunkID.make(series: series, index: 3))
        #expect(SeriesChunkID.make(series: series, index: 3) != SeriesChunkID.make(series: series, index: 4))
        #expect(SeriesChunkID.make(series: series, index: 0) != SeriesChunkID.make(series: UUID(), index: 0))
        #expect(SeriesChunkID.all(for: series).count == SeriesKind.maxChunks)
        #expect(SeriesChunkID.all(for: series).first == SeriesChunkID.make(series: series, index: 0))
    }

    @Test func aChunkSpansTheTimeOfItsPointsInsideTheSeries() throws {
        let series = Self.info(count: 1_200)
        let records = SeriesMapper.records(series, as: Self.heartbeat, kind: .heartbeat, points: Self.beats(1_200))
        let first = try #require(records.dropFirst().first)

        #expect(first.startMicros == HealthSample.micros(Self.start))
        #expect(first.endMicros == HealthSample.micros(Self.start.addingTimeInterval(999 * 0.8)))
        #expect(records.allSatisfy { $0.endMicros >= $0.startMicros })
        #expect(records[0].startMicros == HealthSample.micros(series.start))
        #expect(records[0].endMicros == HealthSample.micros(series.end))
    }

    @Test func pointsBeyondTheCapAreCountedNotSent() throws {
        let cap = SeriesKind.heartbeat.pointsPerChunk * SeriesKind.maxChunks
        let series = Self.info(count: cap + 40)
        let records = SeriesMapper.records(series, as: Self.heartbeat, kind: .heartbeat, points: Self.beats(cap + 40))

        #expect(records.count == 1 + SeriesKind.maxChunks)
        #expect(records[0].payload.series == SeriesSummary(count: cap + 40, chunks: SeriesKind.maxChunks, omitted: 40))
    }

    @Test func aSeriesWhosePointsCouldNotBeReadIsMarkedIncompleteAndHasNoChunks() {
        let records = SeriesMapper.records(Self.info(count: 10), as: Self.route, kind: .route, points: nil)

        #expect(records.count == 1)
        #expect(records[0].payload.series == SeriesSummary(count: 10, chunks: 0, incomplete: true))
        #expect(SeriesMapper.records(Self.info(count: 0), as: Self.route, kind: .route, points: []).count == 1)
    }

    @Test func aFullRouteChunkFitsTheServersSampleLimitAndEveryBatchTheBatchLimits() throws {
        let worst = (0..<SeriesKind.route.pointsPerChunk).map { _ in
            [12_345.123, -52.12345678901234, 133.12345678901234, 1_234.5, 123.4]
        }
        let chunk = HealthSample(
            uuid: UUID(), type: Self.route, startMicros: 1, endMicros: 2,
            payload: SamplePayload(
                kind: .seriesChunk, sourceBundleId: "test.source",
                chunk: SeriesChunk(series: UUID(), index: 0, points: SeriesPoints.rounded(worst, kind: .route))))
        #expect(try PreparedSample.make(chunk) != nil)

        let records = SeriesMapper.records(
            Self.info(count: 30_000), as: Self.route, kind: .route, points: Self.fixes(30_000))
        let prepared = try records.compactMap(PreparedSample.make)
        #expect(prepared.count == records.count)
        let batches = BatchSealer.chunks(prepared)
        #expect(batches.allSatisfy { $0.count <= UploadBatch.maxSamples })
        #expect(batches.allSatisfy { $0.map(\.ciphertextSize).reduce(0, +) <= UploadBatch.maxCiphertextBytes })
    }

    @Test func pointsAreRoundedAndLocationsKeepTheirFixedColumns() {
        let rounded = SeriesPoints.rounded([[1.23456789, 52.123456789012, 13.123456789012, 34.56789, 4.26789]], kind: .route)
        #expect(rounded == [[1.235, 52.1234568, 13.1234568, 34.6, 4.3]])
        #expect(SeriesPoints.rounded([[0.80000001, 1]], kind: .heartbeat) == [[0.8, 1]])
    }

    @Test func aSeriesPayloadRoundTripsAndOtherPayloadsStayAsTheyWere() throws {
        let payload = SamplePayload(
            kind: .series, series: SeriesSummary(count: 3, chunks: 1, omitted: 2, incomplete: true))
        #expect(try JSONDecoder().decode(SamplePayload.self, from: payload.encoded()) == payload)
        let plain = String(decoding: try SamplePayload(kind: .quantity, value: 1, unit: "count").encoded(), as: UTF8.self)
        #expect(!plain.contains("series") && !plain.contains("chunk"))
    }

    @Test func bothSeriesTypesAreReadAndAskedForButNotObserved() {
        #expect(HealthTypeCatalog.sampleType(named: Self.heartbeat) is HKSeriesType)
        #expect(HealthTypeCatalog.sampleType(named: Self.route) is HKSeriesType)
        #expect(HealthTypeCatalog.readable[Self.heartbeat] != nil && HealthTypeCatalog.readable[Self.route] != nil)
        #expect(HealthTypeCatalog.requestable.contains { $0 is HKSeriesType })
        #expect(!HealthTypeCatalog.observable.contains { $0 is HKSeriesType || $0 is HKCorrelationType })
        #expect(HealthTypeCatalog.observable.contains { $0 is HKWorkoutType })
    }

    @Test func deletingASeriesAlsoDeletesItsPossibleChunks() {
        let series = UUID()
        let expanded = HealthKitChangeSource.deletions([series, UUID()], of: Self.route)
        #expect(expanded.count == 2 + 2 * SeriesKind.maxChunks)
        #expect(expanded.contains(SeriesChunkID.make(series: series, index: 7)))
        let other = UUID()
        #expect(HealthKitChangeSource.deletions([other], of: "HKQuantityTypeIdentifierHeartRate") == [other])
    }

    @Test func aSeriesUploadsAsManySamplesAsItHasRecordsAndKeepsTheServersLimits() async throws {
        let fixture = try SyncFixture()
        fixture.change { $0.keys.groups["workouts"] = .init() }
        let records = SeriesMapper.records(
            Self.info(count: 30_000), as: Self.route, kind: .route, points: Self.fixes(30_000))
        let source = FakeHealthSource([Self.route: [(records, [])]])

        let report = try await fixture.engine(source).run()

        #expect(report.uploaded == records.count)
        #expect(fixture.server.batches.allSatisfy { $0.group == "workouts" })
        #expect(fixture.server.batches.count > 1)
        #expect(fixture.server.batches.allSatisfy { $0.samples.count <= UploadBatch.maxSamples })
        #expect(fixture.server.batches.flatMap(\.samples).count == records.count)
    }
}
