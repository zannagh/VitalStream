import Foundation
import Testing
@testable import VitalStreamKit

/// The phone's hourly summaries: the exact texts of the shared fixture, the records, the days and the hours.
struct HourlySummaryTests {
    private static let hour = HourlySummarizer.hourMicros
    private static let day = HourlySummarizer.dayMicros
    private static let user = UUID(uuidString: "00000000-0000-4000-8000-000000000001")!
    private static let heart = "HKQuantityTypeIdentifierHeartRate"

    @Test func theWrittenFixtureTextsAreWhatThePhoneWrites() throws {
        let cases = try VectorFile.load("vs1/hourly-summary.json")["written"].array
        #expect(cases.count == 4)
        for entry in cases {
            let hours = try entry["hours"].array.map(Self.hour(of:))
            let (type, unit, name) = (try entry["type"].string, try entry["unit"].string, try entry["name"].string)
            let payload = SamplePayload(kind: .hourlySummary, hourlySummary: HourlySummaryPayload(type: type, unit: unit, hours: hours))
            let text = String(decoding: try payload.encoded(), as: UTF8.self)
            let written = try entry["payload"].string
            #expect(text == written, "\(name)")
            #expect(try JSONDecoder().decode(SamplePayload.self, from: Data(text.utf8)) == payload)
            let recordType = try entry["recordType"].string
            #expect(HourlySummaryType.of(group: VS1TypeGroups.group(of: type) ?? "") == recordType)
        }
    }

    private static func hour(of row: JSON) throws -> HourlySummaryHour {
        let cells = try row.array
        let start = try cells[0].string
        return HourlySummaryHour(
            startMicros: try #require(Int64(start)), count: Int(try cells[1].int64), min: try number(cells[2]),
            max: try number(cells[3]), mean: try number(cells[4]))
    }

    // A JSON number; 0 and 1 come back from JSONSerialization looking like booleans, which `double` refuses.
    private static func number(_ cell: JSON) throws -> Double {
        if let value = try? cell.double {
            return value
        }
        return Double(try cell.int64)
    }

    @Test func aRecordIsOfItsTypesGroupAndNeverOfAnother() throws {
        let start = Int64(Date(timeIntervalSince1970: 1_793_000_000).timeIntervalSince1970) / 86_400 * Self.day
        let hours = [HourlySummaryHour(startMicros: start, count: 1, min: 60, max: 60, mean: 60)]
        let record = try #require(HourlySummaryRecord.make(innerType: Self.heart, group: "vitals", unit: "count/min", hours: hours, dayStart: start, userId: Self.user))
        #expect(record.type == "VitalStreamSummaryVitals")
        #expect(record.startMicros == start && record.endMicros == start + Self.day)
        #expect(record.payload.kind == .hourlySummary && record.payload.hourlySummary?.type == Self.heart)

        // Never into another group, never a type that is not a quantity, never an empty or misplaced day.
        #expect(HourlySummaryRecord.make(innerType: Self.heart, group: "activity", unit: "count/min", hours: hours, dayStart: start, userId: Self.user) == nil)
        #expect(HourlySummaryRecord.make(innerType: "HKCategoryTypeIdentifierSleepAnalysis", group: "sleep", unit: "", hours: hours, dayStart: start, userId: Self.user) == nil)
        #expect(HourlySummaryRecord.make(innerType: Self.heart, group: "vitals", unit: "count/min", hours: [], dayStart: start, userId: Self.user) == nil)
        #expect(HourlySummaryRecord.make(innerType: Self.heart, group: "vitals", unit: "count/min", hours: hours, dayStart: start + Self.hour, userId: Self.user) == nil)
    }

    @Test func theUuidDependsOnAccountTypeAndDayOnly() {
        let one = HourlySummaryIdentity.uuid(userId: Self.user, type: Self.heart, dayStart: 0)
        // A retry, a crash or a reinstall (a new salt, a new pairing) writes the same uuid, so the server refuses a second.
        #expect(one == HourlySummaryIdentity.uuid(userId: Self.user, type: Self.heart, dayStart: 0))
        #expect(one != HourlySummaryIdentity.uuid(userId: Self.user, type: Self.heart, dayStart: Self.day))
        #expect(one != HourlySummaryIdentity.uuid(userId: Self.user, type: "HKQuantityTypeIdentifierStepCount", dayStart: 0))
        #expect(one != HourlySummaryIdentity.uuid(userId: UUID(), type: Self.heart, dayStart: 0))
        #expect(one.uuidString.lowercased().dropFirst(14).first == "8")
    }

    @Test func valuesCountInTheHourTheyStart() {
        let values = [
            QuantityValue(startMicros: 10, value: 50, unit: "count/min"),
            QuantityValue(startMicros: Self.hour - 1, value: 70, unit: "count/min"),
            QuantityValue(startMicros: Self.hour, value: 1e308, unit: "count/min"),
            QuantityValue(startMicros: Self.hour + 5, value: 1e308, unit: "count/min"),
            QuantityValue(startMicros: 2 * Self.hour, value: .nan, unit: "count/min"),
            QuantityValue(startMicros: Self.day, value: 99, unit: "count/min"),
            QuantityValue(startMicros: -1, value: 99, unit: "count/min"),
        ]
        let hours = HourlySummarizer.hours(of: values, dayStart: 0)
        #expect(hours == [
            HourlySummaryHour(startMicros: 0, count: 2, min: 50, max: 70, mean: 60),
            HourlySummaryHour(startMicros: Self.hour, count: 2, min: 1e308, max: 1e308, mean: 1e308),
        ])
    }

    @Test func aDayIsWrittenOnceItEndedTwoDaysAgo_aYearBackAt14ADay() {
        let now = 1000 * Self.day + 5 * Self.hour
        let first = HourlySummaryDays.due(next: nil, nowMicros: now)
        #expect(first.count == 14 && first.first == (1000 - 366) * Self.day)
        // The day before yesterday ended 29 hours ago: not yet; the day before it, 53 hours ago: due.
        #expect(HourlySummaryDays.due(next: 997 * Self.day, nowMicros: now) == [997 * Self.day])
        #expect(HourlySummaryDays.due(next: 998 * Self.day, nowMicros: now).isEmpty)
    }
}
