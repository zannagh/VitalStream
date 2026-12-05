import Foundation
import Testing
@testable import VitalStreamKit

/// `test/vectors/vs1/no-manifest.json`, shared with the server.
struct NoManifestVectorTests {
    private let vector: JSON

    init() throws {
        vector = try VectorFile.load("vs1/no-manifest.json")
    }

    @Test func acceptedVerify() throws {
        #expect(try vector["max_age_ms"].int64 == Int64(NoManifestStatement.maxAge * 1000))
        let entries = try vector["accepted"].array
        #expect(entries.count == 3)
        for entry in entries {
            let message = try NoManifestStatement.message(userId: try entry["user_id"].uuid, issuedAtMs: try entry["issued_at_ms"].int64)
            #expect(message == (try entry["message"].hex))
            #expect(try isValid(entry), "\(try entry["name"].string)")
        }
    }

    @Test func refusedDoNotVerify() throws {
        let entries = try vector["refused"].array
        #expect(entries.count == 9)
        for entry in entries {
            #expect(try !isValid(entry), "\(try entry["name"].string)")
        }
    }

    private func isValid(_ entry: JSON) throws -> Bool {
        NoManifestStatement.isValid(
            try entry["signature"].hex,
            queueSigningKey: try vector["queue_signing_public_key"].hex,
            userId: try entry["user_id"].uuid,
            issuedAtMs: try entry["issued_at_ms"].int64,
            now: Date(timeIntervalSince1970: Double(try entry["now_ms"].int64) / 1000)
        )
    }
}
