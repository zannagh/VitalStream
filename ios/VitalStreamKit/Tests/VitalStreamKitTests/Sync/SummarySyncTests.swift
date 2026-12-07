import Foundation
import Testing
@testable import VitalStreamKit

/// The sync writes the due hourly summaries after the history, only with a summary reader and while history may go out.
struct SummarySyncTests {
    private static let heart = "HKQuantityTypeIdentifierHeartRate"
    private static let steps = "HKQuantityTypeIdentifierStepCount"
    private static let day = HourlySummarizer.dayMicros
    let fixture: SyncFixture

    init() throws {
        fixture = try SyncFixture()
    }

    /// One heart rate value at noon of every day, none of steps; Health answers in time unless told otherwise.
    private final class Reader: QuantityDayReading, @unchecked Sendable {
        enum Mode { case answers, silent, fails, cancels }
        let asked = Locked<[String]>([])
        let mode: Mode

        init(silent: Bool = false, mode: Mode? = nil) {
            self.mode = mode ?? (silent ? .silent : .answers)
        }

        func values(of type: String, fromMicros: Int64, beforeMicros: Int64) async throws -> [QuantityValue] {
            asked.withLock { $0.append(type) }
            switch mode {
            case .silent: throw SyncStop.healthTimedOut
            case .fails: throw URLError(.cannotDecodeContentData)
            case .cancels: withUnsafeCurrentTask { $0?.cancel() }
            case .answers: break
            }
            return type == SummarySyncTests.heart ? [QuantityValue(startMicros: fromMicros + 12 * HourlySummarizer.hourMicros, value: 60, unit: "count/min")] : []
        }
    }

    private func source() -> FakeHealthSource {
        FakeHealthSource([Self.heart: [([], [])], Self.steps: [([], [])]], recent: [:])
    }

    private var summaries: [UploadSample] {
        fixture.server.batches.flatMap(\.samples).filter { HourlySummaryType.isSummaryType($0.type) }
    }

    @Test func dueDaysAreWrittenAsOneRecordPerTypeWithValues_andTheNextRunGoesOnFromThere() async throws {
        let reader = Reader()
        _ = try await fixture.engine(source(), summaries: reader, permission: { .everything }).run()

        let sent = summaries
        #expect(sent.count == HourlySummaryDays.perRun)
        #expect(Set(sent.map(\.type)) == ["VitalStreamSummaryVitals"])
        let firstDay = try #require(sent.map(\.startUs).min())
        #expect(sent.allSatisfy { $0.endUs == $0.startUs + Self.day && $0.startUs % Self.day == 0 })
        #expect(sent.first { $0.startUs == firstDay }?.uuid == HourlySummaryIdentity.uuid(userId: FakeSyncServer.userId, type: Self.heart, dayStart: firstDay))
        let loaded = try fixture.states.load()
        let state = try #require(loaded)
        #expect(state.summaryNext["vitals"] == firstDay + Int64(HourlySummaryDays.perRun) * Self.day)
        // Steps were asked for, had nothing, and wrote nothing.
        #expect(reader.asked.withLock { $0 }.contains(Self.steps))

        _ = try await fixture.engine(source(), summaries: reader, permission: { .everything }).run()
        #expect(summaries.count == 2 * HourlySummaryDays.perRun)
        #expect(Set(summaries.map(\.uuid)).count == summaries.count)
    }

    @Test func nothingIsWrittenWithoutAReader_orWhileHistoryWaits_orWhileHealthIsSilent() async throws {
        _ = try await fixture.engine(source(), permission: { .everything }).run()
        #expect(summaries.isEmpty)

        let reader = Reader()
        _ = try? await fixture.engine(source(), summaries: reader, permission: { UploadPermission(recent: true, history: false) }).run()
        #expect(summaries.isEmpty && reader.asked.withLock { $0 }.isEmpty)

        _ = try await fixture.engine(source(), summaries: Reader(silent: true), permission: { .everything }).run()
        #expect(summaries.isEmpty)
        #expect(try fixture.states.load()?.summaryNext["vitals"] == nil)
    }

    @Test func anErrorEndsOnlyTheSummaries_theSyncStillCompletes() async throws {
        let report = try await fixture.engine(source(), summaries: Reader(mode: .fails), permission: { .everything }).run()
        #expect(report.uploaded == 0)
        #expect(try fixture.states.load()?.lastCompleted != nil)
        #expect(summaries.isEmpty)
    }

    @Test func aRefusedBatchPausesSummariesForAWeek_soTheNextSyncDoesNotAskAgain() async throws {
        fixture.change { $0.postFailures = [APIError.status(422)] }
        _ = try await fixture.engine(source(), summaries: Reader(), permission: { .everything }).run()
        let loaded = try fixture.states.load()
        let until = try #require(loaded?.summariesPausedUntil)
        #expect(until == FakeSyncServer.now.addingTimeInterval(SyncState.summaryPause))
        #expect(loaded?.summaryNext["vitals"] == nil)
        // The fake server keeps what it refused too: one day's record.
        let refused = summaries.count
        #expect(refused == 1)

        let reader = Reader()
        _ = try await fixture.engine(source(), summaries: reader, permission: { .everything }).run()
        #expect(reader.asked.withLock { $0 }.isEmpty)
        #expect(summaries.count == refused)

        fixture.advance(by: SyncState.summaryPause)
        _ = try await fixture.engine(source(), summaries: reader, permission: { .everything }).run()
        #expect(summaries.count == refused + HourlySummaryDays.perRun)
    }

    @Test func fullStoragePausesOnlyTheSummariesForAWeek() async throws {
        fixture.change { $0.postFailures = [APIError.status(413)] }
        _ = try await fixture.engine(source(), summaries: Reader(), permission: { .everything }).run()
        let loaded = try fixture.states.load()
        #expect(loaded?.summariesPausedUntil == FakeSyncServer.now.addingTimeInterval(SyncState.summaryPause))
        // Other uploads do not wait for the summaries.
        #expect(loaded?.pausedUntil == nil)
    }

    @Test func aCancelledSyncStopsBetweenTypes() async throws {
        let reader = Reader(mode: .cancels)
        _ = try? await fixture.engine(source(), summaries: reader, permission: { .everything }).run()
        // Groups go in order (activity, then vitals): the first type asked cancels, and no other is asked.
        #expect(reader.asked.withLock { $0 } == [Self.steps])
        #expect(summaries.isEmpty)
    }
}
