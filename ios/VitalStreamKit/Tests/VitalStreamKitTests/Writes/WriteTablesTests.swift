import Foundation
import Testing
@testable import VitalStreamKit

struct WriteTablesTests {
    @Test func theAllowListIsTheServersFileByteForByte() throws {
        let server = try VectorFile.repositoryFile("src/VitalStream.Authentication/Writes/vs1-writable-types.json")
        let ours = try Data(contentsOf: try #require(
            Bundle.module.url(forResource: "vs1-writable-types", withExtension: "json")))
        #expect(server == ours)
        #expect(WritableTypes.all.count > 40)
    }

    @Test func tiersFollowTheServersCatalogue() throws {
        let restricted = [
            "HKQuantityTypeIdentifierBloodGlucose", "HKQuantityTypeIdentifierBloodPressureSystolic",
            "HKQuantityTypeIdentifierBloodPressureDiastolic", "HKQuantityTypeIdentifierDietaryCarbohydrates",
            "HKQuantityTypeIdentifierBloodAlcoholContent", "HKQuantityTypeIdentifierNumberOfAlcoholicBeverages",
            "HKCategoryTypeIdentifierSexualActivity", "HKCategoryTypeIdentifierMenstrualFlow",
        ]
        for type in restricted {
            #expect(WriteTier.of(type) == .restricted, Comment(rawValue: type))
        }
        #expect(WriteTier.of("HKQuantityTypeIdentifierInsulinDelivery") == .blocked)
        #expect(WriteTier.of("HKQuantityTypeIdentifierBodyMass") == .standard)
        // Every listed type that the server's source calls restricted is restricted here too.
        let source = String(decoding: try VectorFile.repositoryFile(
            "src/VitalStream.Authentication/Credentials/WriteTiers.cs"), as: UTF8.self)
        for match in source.matches(of: /"(HK[A-Za-z]+)"/) {
            let name = String(match.1)
            let expected: WriteTier = name.contains("Insulin") || name.contains("Medication") ? .blocked : .restricted
            #expect(WriteTier.of(name) == expected, Comment(rawValue: name))
        }
    }

    @Test func noWritableTypeIsBlocked() {
        #expect(WritableTypes.all.keys.allSatisfy { WriteTier.of($0) != .blocked })
    }
}
