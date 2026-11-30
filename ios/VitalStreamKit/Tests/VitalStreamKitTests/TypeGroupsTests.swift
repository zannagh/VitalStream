import Foundation
import Testing
@testable import VitalStreamKit

/// The bundled type-group map must stay identical to the server's.
struct TypeGroupsTests {
    @Test func theBundledMapIsTheServersFile() throws {
        let server = try VectorFile.repositoryFile("src/VitalStream.Crypto/TypeGroups/vs1-type-groups.json")
        let bundled = try Data(contentsOf: try #require(VS1TypeGroups.bundledFile))
        #expect(bundled == server)
    }

    @Test func lookupsUseTheMap() {
        #expect(VS1TypeGroups.group(of: "HKQuantityTypeIdentifierHeartRate") == "vitals")
        #expect(VS1TypeGroups.group(of: "HKCategoryTypeIdentifierSleepAnalysis") == "sleep")
        #expect(VS1TypeGroups.group(of: "HKQuantityTypeIdentifierUnknown") == nil)
        #expect(VS1TypeGroups.groups.isSuperset(of: ["activity", "body", "vitals", "sleep"]))
    }
}
