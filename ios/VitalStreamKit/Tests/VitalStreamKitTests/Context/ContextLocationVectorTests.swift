import Foundation
import Testing
@testable import VitalStreamKit

/// `test/vectors/vs1/context-location.json`: the exact plaintext of each location source, its type and its group.
struct ContextLocationVectorTests {
    private let vector: JSON

    init() throws {
        vector = try VectorFile.load("vs1/context-location.json")
    }

    private func location(_ item: JSON) throws -> LocationPayload {
        let kind = item["activity_kind"].isNull ? nil : ActivityKind(rawValue: try item["activity_kind"].string)
        return LocationPayload(
            latitude: try item["latitude"].double,
            longitude: try item["longitude"].double,
            accuracyMeters: try item["accuracy_meters"].double,
            source: try #require(LocationPayload.Source(rawValue: try item["source"].string)),
            activityKind: kind,
            speed: item["speed"].isNull ? nil : try item["speed"].double,
            timeMicros: try item["time_micros"].int64)
    }

    @Test func everyCaseSealsToTheVectorsBytesAndType() throws {
        let cases = try vector["cases"].array
        #expect(cases.count == 10)
        for item in cases {
            let name = try item["name"].string
            let place = try location(item)
            var payload = SamplePayload(kind: .location, location: place)
            SeriesPadding.fill(&payload, to: ContextEvent.payloadSize)
            let encoded = try payload.encoded()

            #expect(String(decoding: encoded, as: UTF8.self) == (try item["payload"].string), "\(name)")
            #expect(encoded.count == ContextEvent.payloadSize, "\(name)")
            let event = ContextEvent(time: Date(), location: place)
            #expect(event.type == (try item["type"].string), "\(name)")
            #expect(VS1TypeGroups.group(of: event.type) == (try item["group"].string), "\(name)")
        }
    }

    @Test func everyContextTypeIsListedAndInItsGroup() {
        #expect(ContextEvent.types.allSatisfy { VS1TypeGroups.group(of: $0) != nil })
        #expect(VS1TypeGroups.group(of: ContextEvent.trackType) == "location")
        #expect(VS1TypeGroups.group(of: ContextEvent.visitType) == "location")
        #expect(VS1TypeGroups.group(of: ContextEvent.workoutType) == "location")
    }

    @Test func anUnknownOrNegativeSpeedIsLeftOut() {
        let place = LocationPayload(latitude: 0.001, longitude: 0.002, accuracyMeters: 5, source: .activity, speed: -1)

        #expect(place.speed == nil)
    }
}
