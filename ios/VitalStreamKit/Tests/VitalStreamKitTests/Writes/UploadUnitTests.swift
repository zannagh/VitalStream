import Foundation
import HealthKit
import Testing
@testable import VitalStreamKit

/// The units samples are stored in, as the server's pages show them, from the shared `test/vectors/upload-units.json`.
struct UploadUnitTests {
    private struct File: Decodable {
        let types: [String: Entry]
    }

    private struct Entry: Decodable {
        let catalog: String
        let stored: String
        let storedPerCatalogUnit: Double
    }

    @Test func everyWritableQuantityIsStoredInTheListedUnit() throws {
        let data = try VectorFile.repositoryFile("test/vectors/upload-units.json")
        let listed = try JSONDecoder().decode(File.self, from: data).types
        #expect(Set(listed.keys) == Set(WritableTypes.all.filter { !$0.value.isCategory }.keys))
        for (name, entry) in listed {
            let comment = Comment(rawValue: name)
            let type = HKQuantityType(HKQuantityTypeIdentifier(rawValue: name))
            let catalog = try #require(HealthUnits.unit(entry.catalog, for: type), comment)
            let uploaded = try #require(HealthUnits.value(of: HKQuantity(unit: catalog, doubleValue: 1000)), comment)
            #expect(entry.catalog == WritableTypes.entry(for: name)?.unit, comment)
            #expect(uploaded.unit == entry.stored, comment)
            #expect(abs(uploaded.value - 1000 * entry.storedPerCatalogUnit) < 1e-9, comment)
        }
    }
}
