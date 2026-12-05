import Foundation
import Testing
@testable import VitalStreamKit

/// `test/vectors/vs1/manifest-segments.json`, shared with the server: the phone splits its waiting list as the server
/// splits a request.
struct ManifestSegmentsVectorTests {
    @Test func everyCaseSplitsAsPublished() throws {
        let cases = try VectorFile.load("vs1/manifest-segments.json")["cases"].array
        #expect(cases.count == 11)
        for entry in cases {
            let name = try entry["name"].string
            let changes = try entry["changes"].array.map { try $0.int64 }
            let expected = try entry["segments"].array.map { try $0.array.map { Int(try $0.int64) } }
            let split = PhoneManifestSlotRules.segments(Array(changes.indices)) { changes[$0] == KeyChangeKind.timeCorrection.rawValue }
            #expect(split == expected, "\(name)")
        }
    }
}
