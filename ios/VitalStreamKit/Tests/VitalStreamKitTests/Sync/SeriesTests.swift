import Foundation
import HealthKit
import Testing
@testable import VitalStreamKit

/// Heartbeat series and workout routes: one summary record, then the points in bounded, equal-sized chunks. Synthetic
/// points only.
struct SeriesTests {
    private static let heartbeat = "HKDataTypeIdentifierHeartbeatSeries"
    private static let route = "HKWorkoutRouteTypeIdentifier"
    private static let start = Date(timeIntervalSince1970: 1_800_000_000)

    private static func info(count: Int, seconds: Double = 600, uuid: UUID = UUID()) -> SeriesInfo {
        SeriesInfo(
            uuid: uuid, start: start, end: start.addingTimeInterval(seconds), count: count,
            sourceName: "Synthetic", sourceBundleId: "test.source", metadata: nil)
    }

    private static func beats(_ count: Int) -> [[Double]] {
        (0..<count).map { [Double($0) * 0.8, $0 == 5 ? 1 : 0] }
    }

    private static func fixes(_ count: Int) -> [[Double]] {
        (0..<count).map { [Double($0), 52.1234567 + Double($0) * 1e-5, 13.7654321, 34.5, 4.2] }
    }

    private static func records(_ series: SeriesInfo, kind: SeriesKind, points: [[Double]]) -> [HealthSample] {
        SeriesMapper.records(
            series, as: kind == .heartbeat ? heartbeat : route, kind: kind, points: points)
    }

    @Test func aSeriesIsOneSummaryAndItsPointsInChunks() throws {
        let series = Self.info(count: 2_300)
        let records = Self.records(series, kind: .heartbeat, points: Self.beats(2_300))

        #expect(records.count == 4)
        let summary = records[0]
        #expect(summary.type == Self.heartbeat && summary.payload.kind == .series)
        #expect(summary.payload.series == SeriesSummary(count: 2_300, chunks: 3))
        let chunks = records.dropFirst()
        #expect(chunks.allSatisfy { $0.payload.kind == .seriesChunk && $0.type == Self.heartbeat })
        #expect(chunks.compactMap { $0.payload.chunk?.points.count } == [1_000, 1_000, 300])
        #expect(chunks.compactMap { $0.payload.chunk?.index } == [0, 1, 2])
        #expect(chunks.allSatisfy { $0.payload.chunk?.series == summary.uuid })
        #expect(Set(records.map(\.uuid)).count == 4)
    }

    @Test func idsAreDerivedFromTheSeriesUuidAloneSoTheySurviveRePairingAndRotation() {
        let series = UUID()
        #expect(SeriesIDs.summary(of: series) == SeriesIDs.summary(of: series))
        #expect(SeriesIDs.chunk(of: series, index: 0) == SeriesIDs.chunk(of: series, index: 0))
        // Two syncs of one series, as before and after a re-pairing, upload the same samples.
        let first = Self.records(Self.info(count: 3, uuid: series), kind: .heartbeat, points: Self.beats(3))
        let again = Self.records(Self.info(count: 3, uuid: series), kind: .heartbeat, points: Self.beats(3))
        #expect(first.map(\.uuid) == again.map(\.uuid))
    }

    @Test func theServerCannotRelateTheIdsToHealthKitsOrToEachOther() {
        let series = UUID()
        #expect(SeriesIDs.summary(of: series) != series)
        #expect(SeriesIDs.chunk(of: series, index: 0) != SeriesIDs.chunk(of: series, index: 1))
        #expect(SeriesIDs.chunk(of: series, index: 0) != SeriesIDs.summary(of: series))
        #expect(SeriesIDs.summary(of: series) != SeriesIDs.summary(of: UUID()))
        // What the server holds (the summary's id) is not the key of the chunks' ids.
        #expect(SeriesIDs.chunk(of: SeriesIDs.summary(of: series), index: 0) != SeriesIDs.chunk(of: series, index: 0))
    }

    @Test func everyRecordOfASeriesCarriesTheSeriesStartAndEnd() {
        let series = Self.info(count: 1_200)
        let records = Self.records(series, kind: .heartbeat, points: Self.beats(1_200))

        #expect(records.allSatisfy { $0.startMicros == HealthSample.micros(series.start) })
        #expect(records.allSatisfy { $0.endMicros == HealthSample.micros(series.end) })
    }

    @Test func everyChunkHasTheSamePaddedSize_TheLastOneToo() throws {
        for kind in [SeriesKind.heartbeat, .route] {
            let points = kind == .heartbeat ? Self.beats(2_300) : Self.fixes(1_300)
            let records = Self.records(Self.info(count: points.count), kind: kind, points: points)
            let sizes = try records.dropFirst().map { try $0.payload.encoded().count }

            #expect(sizes.count == 3 && sizes.allSatisfy { $0 == kind.chunkBytes })
            let sealed = try records.dropFirst().map { try #require(try PreparedSample.make($0)).ciphertextSize }
            #expect(Set(sealed).count == 1)
        }
    }

    @Test func theFullestChunkFitsItsSizeAndTheServersLimits() throws {
        let worstRoute = (0..<SeriesKind.route.pointsPerChunk).map { _ in
            [99_999.123, -52.12345678901234, 133.12345678901234, 1_234.5, 123.4]
        }
        let worstBeats = (0..<SeriesKind.heartbeat.pointsPerChunk).map { _ in [99_999.123, 1] }
        for (kind, points) in [(SeriesKind.route, worstRoute), (.heartbeat, worstBeats)] {
            let records = Self.records(Self.info(count: points.count), kind: kind, points: points)
            let chunk = try #require(records.last)
            #expect(try chunk.payload.encoded().count == kind.chunkBytes)
            #expect(try PreparedSample.make(chunk) != nil)
        }
        let records = Self.records(Self.info(count: 30_000), kind: .route, points: Self.fixes(30_000))
        let prepared = try records.compactMap(PreparedSample.make)
        #expect(prepared.count == records.count)
        let batches = BatchSealer.chunks(prepared)
        #expect(batches.allSatisfy { $0.count <= UploadBatch.maxSamples })
        #expect(batches.allSatisfy { $0.map(\.ciphertextSize).reduce(0, +) <= UploadBatch.maxCiphertextBytes })
    }

    @Test func pointsBeyondTheCapAreCountedFromTheSeriesCountNotSent() {
        let cap = SeriesKind.cap(.heartbeat)
        let records = Self.records(Self.info(count: cap + 40), kind: .heartbeat, points: Self.beats(cap))

        #expect(records.count == 1 + SeriesKind.maxChunks)
        #expect(records[0].payload.series == SeriesSummary(count: cap + 40, chunks: SeriesKind.maxChunks, omitted: 40))
    }

    @Test func aShortReadIsReadAgainAndNeverUploadedAsTheSeries() async throws {
        let calls = Locked(0)
        let points = Self.beats(10)

        let loaded = try await SeriesLoader.load(count: 10, cap: 1_000, pause: .zero) {
            let call = calls.withLock { value -> Int in
                value += 1
                return value
            }
            return call < 3 ? SeriesLoader.Read(points: [], delivered: 4) : SeriesLoader.Read(points: points, delivered: 10)
        }
        #expect(loaded == points && calls.withLock { $0 } == 3)

        let short = Locked(0)
        await #expect(throws: SyncStop.healthIncomplete) {
            _ = try await SeriesLoader.load(count: 10, cap: 1_000, pause: .zero) {
                short.withLock { $0 += 1 }
                return SeriesLoader.Read(points: [], delivered: 9)
            }
        }
        #expect(short.withLock { $0 } == SeriesLoader.attempts)
    }

    @Test func aSeriesLongerThanTheCapNeedsOnlyTheCap() async throws {
        let loaded = try await SeriesLoader.load(count: 500_000, cap: 64_000, pause: .zero) {
            SeriesLoader.Read(points: Self.beats(3), delivered: 64_000)
        }
        #expect(loaded.count == 3)
    }

    @Test func aReadErrorOrCancellationEndsTheLoadAtOnce() async {
        struct Boom: Error {}
        let calls = Locked(0)
        await #expect(throws: Boom.self) {
            _ = try await SeriesLoader.load(count: 5, cap: 100, pause: .zero) {
                calls.withLock { $0 += 1 }
                throw Boom()
            }
        }
        #expect(calls.withLock { $0 } == 1)

        let task = Task {
            try await SeriesLoader.load(count: 5, cap: 100, pause: .zero) {
                calls.withLock { $0 += 1 }
                return SeriesLoader.Read(points: [], delivered: 5)
            }
        }
        task.cancel()
        await #expect(throws: CancellationError.self) { _ = try await task.value }
    }

    @Test func pointsAreRoundedAndLocationsKeepTheirFixedColumns() {
        let rounded = SeriesPoints.rounded([[1.23456789, 52.123456789012, 13.123456789012, 34.56789, 4.26789]], kind: .route)
        #expect(rounded == [[1.235, 52.1234568, 13.1234568, 34.6, 4.3]])
        #expect(SeriesPoints.rounded([[0.80000001, 1]], kind: .heartbeat) == [[0.8, 1]])
    }

    @Test func aSeriesPayloadRoundTripsAndOtherPayloadsStayAsTheyWere() throws {
        let payload = SamplePayload(kind: .series, series: SeriesSummary(count: 3, chunks: 1, omitted: 2), pad: "00")
        #expect(try JSONDecoder().decode(SamplePayload.self, from: payload.encoded()) == payload)
        let plain = String(decoding: try SamplePayload(kind: .quantity, value: 1, unit: "count").encoded(), as: UTF8.self)
        #expect(!plain.contains("series") && !plain.contains("chunk") && !plain.contains("pad"))
    }

    @Test func routesAreOffUntilTheOwnerTurnsThemOnAndTheirTypeIsAskedForThen() {
        #expect(!HealthTypeCatalog.names().contains(Self.route))
        #expect(HealthTypeCatalog.names(optedIn: ["routes"]).contains(Self.route))
        #expect(HealthTypeCatalog.names().contains(Self.heartbeat))
        #expect(!HealthTypeCatalog.requestable().contains { $0 is HKSeriesType && $0.identifier == Self.route })
        #expect(HealthTypeCatalog.requestable(optedIn: ["routes"]).contains { $0.identifier == Self.route })
        #expect(HealthTypeCatalog.requestable().contains { $0.identifier == Self.heartbeat })
    }

    @Test func bothSeriesTypesAreReadButNotObserved() {
        #expect(HealthTypeCatalog.sampleType(named: Self.heartbeat) is HKSeriesType)
        #expect(HealthTypeCatalog.sampleType(named: Self.route) is HKSeriesType)
        #expect(HealthTypeCatalog.readable[Self.heartbeat] != nil && HealthTypeCatalog.readable[Self.route] != nil)
        #expect(!HealthTypeCatalog.observable.contains { $0 is HKSeriesType || $0 is HKCorrelationType })
        #expect(HealthTypeCatalog.observable.contains { $0 is HKWorkoutType })
    }

    @Test func aDeletedSeriesIsDeletedUnderItsKeyedSummaryIdOnly() {
        let series = UUID()
        let deleted = HealthKitChangeSource.deletions([series], of: Self.route)
        #expect(deleted == [SeriesIDs.summary(of: series)])
        let other = UUID()
        #expect(HealthKitChangeSource.deletions([other], of: "HKQuantityTypeIdentifierHeartRate") == [other])
    }

    @Test func aSeriesUploadsAsManySamplesAsItHasRecordsInGroupRoutesAndKeepsTheServersLimits() async throws {
        let fixture = try SyncFixture()
        fixture.change { $0.keys.groups["routes"] = .init() }
        let records = Self.records(Self.info(count: 30_000), kind: .route, points: Self.fixes(30_000))
        let source = FakeHealthSource([Self.route: [(records, [])]])

        let report = try await fixture.engine(source).run()

        #expect(report.uploaded == records.count)
        #expect(fixture.server.batches.allSatisfy { $0.group == "routes" })
        #expect(fixture.server.batches.count > 1)
        #expect(fixture.server.batches.allSatisfy { $0.samples.count <= UploadBatch.maxSamples })
        #expect(fixture.server.batches.flatMap(\.samples).count == records.count)
    }

    @Test func aPhoneWithoutTheRoutesKeySendsNoRoute() async throws {
        let fixture = try SyncFixture()
        let records = Self.records(Self.info(count: 10), kind: .route, points: Self.fixes(10))
        let source = FakeHealthSource([Self.route: [(records, [])]])

        let report = try await fixture.engine(source).run()

        #expect(report.uploaded == 0 && fixture.server.batches.isEmpty)
    }
}
