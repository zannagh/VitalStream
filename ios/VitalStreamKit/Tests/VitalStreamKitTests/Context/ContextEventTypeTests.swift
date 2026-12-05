import Foundation
import Testing
@testable import VitalStreamKit

/// An event keeps the type it was recorded with, so an update never sends a stored event again under another type.
struct ContextEventTypeTests {
    private let directory = FileManager.default.temporaryDirectory.appendingPathComponent("ctx-type-\(UUID().uuidString)")

    @Test func aVisitStoredBeforeTheUpdateStaysALocation() throws {
        try FileManager.default.createDirectory(at: directory, withIntermediateDirectories: true)
        let url = directory.appendingPathComponent("events.json")
        let id = UUID()
        let stored = """
            {"last":1,"events":[{"id":"\(id.uuidString)","time":800000000,"sequence":1,\
            "location":{"latitude":0.001,"longitude":0.002,"accuracyMeters":35,"source":"visitArrival"}}]}
            """
        try Data(stored.utf8).write(to: url)
        let log = FileContextEventLog(url: url, now: { Date(timeIntervalSinceReferenceDate: 800_000_100) })

        #expect(log.events(of: ContextEvent.locationType, after: 0, limit: 10).map(\.id) == [id])
        #expect(log.events(of: ContextEvent.visitType, after: 0, limit: 10).isEmpty)
        log.drop(type: ContextEvent.locationType, upTo: 1)
        #expect(log.events(of: ContextEvent.locationType, after: 0, limit: 10).isEmpty)
    }

    @Test func aNewEventKeepsItsTypeThroughTheLog() throws {
        let visit = ContextEvent(
            time: Date(), location: LocationPayload(latitude: 0.001, longitude: 0.002, accuracyMeters: 35, source: .visitDeparture))

        let decoded = try JSONDecoder().decode(ContextEvent.self, from: JSONEncoder().encode(visit))

        #expect(decoded.type == ContextEvent.visitType)
        #expect(decoded == visit)
    }
}
