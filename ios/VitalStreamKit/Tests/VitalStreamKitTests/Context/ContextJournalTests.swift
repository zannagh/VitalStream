import Foundation
import Testing
@testable import VitalStreamKit

/// The log appends one line per event and writes itself whole only now and then, within the same limits.
struct ContextJournalTests {
    private let directory = FileManager.default.temporaryDirectory.appendingPathComponent("ctx-journal-\(UUID().uuidString)")

    private var url: URL {
        directory.appendingPathComponent("events.json")
    }

    private func log(capacity: Int = FileContextEventLog.capacity) -> FileContextEventLog {
        try? FileManager.default.createDirectory(at: directory, withIntermediateDirectories: true)
        return FileContextEventLog(url: url, now: { Date(timeIntervalSince1970: 1_780_050_100) }, capacity: capacity)
    }

    private func event(_ source: LocationPayload.Source, _ second: Int = 0) -> ContextEvent {
        ContextEvent(
            time: Date(timeIntervalSince1970: 1_780_050_000 + Double(second)),
            location: LocationPayload(latitude: 0.001, longitude: 0.002, accuracyMeters: 5, source: source))
    }

    @Test func pointsAreAppended_AndAnotherInstanceReadsThem() {
        let first = log()
        for second in 0..<10 {
            first.record(event(.activity, second))
        }

        #expect(!FileManager.default.fileExists(atPath: url.path))
        let again = log()
        #expect(again.events(of: ContextEvent.trackType, after: 0, limit: 100).map(\.sequence) == Array(1...10))
        again.record(event(.activity, 11))
        #expect(again.events(of: ContextEvent.trackType, after: 10, limit: 100).map(\.sequence) == [11])
    }

    @Test func theLogIsWrittenWholeAfterAJournalsWorth_AndTheJournalStartsAgain() {
        let log = log()
        for second in 0..<FileContextEventLog.compactEvery {
            log.record(event(.activity, second))
        }

        #expect(FileManager.default.fileExists(atPath: url.path))
        #expect(!FileManager.default.fileExists(atPath: url.deletingPathExtension().appendingPathExtension("journal").path))
        #expect(self.log().events(of: ContextEvent.trackType, after: 0, limit: 1000).count == FileContextEventLog.compactEvery)
    }

    @Test func aLineCutShortByACrash_IsSkipped_AndTheNextOneStillReads() throws {
        log().record(event(.visitArrival))
        let journal = url.deletingPathExtension().appendingPathExtension("journal")
        let handle = try FileHandle(forWritingTo: journal)
        try handle.seekToEnd()
        try handle.write(contentsOf: Data("\n{\"id\":\"cut".utf8))
        try handle.close()

        let again = log()
        again.record(event(.visitDeparture, 1))

        #expect(log().events(of: ContextEvent.visitType, after: 0, limit: 10).map(\.sequence) == [1, 2])
    }

    @Test func aFullLogDropsTrackPointsFirst_AndNeverHoldsMore() {
        let log = log(capacity: 5)
        log.record(event(.visitArrival))
        for second in 1...8 {
            log.record(event(.activity, second))
        }

        let visits = log.events(of: ContextEvent.visitType, after: 0, limit: 10)
        let tracks = log.events(of: ContextEvent.trackType, after: 0, limit: 10)
        #expect(visits.count == 1)
        #expect(tracks.map(\.sequence) == [6, 7, 8, 9])
    }

    @Test func aWipeEmptiesTheJournalToo_AndKeepsTheCounter() {
        let log = log()
        log.record(event(.activity))
        log.wipe()
        log.record(event(.activity, 1))

        #expect(self.log().events(of: ContextEvent.trackType, after: 0, limit: 10).map(\.sequence) == [2])
    }
}
