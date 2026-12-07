import Foundation
import Testing
@testable import VitalStreamKit

/// `test/vectors/vs1/recovery-verifier.json`, shared with the server.
struct RecoveryVerifierVectorTests {
    private let vector: JSON

    init() throws {
        vector = try VectorFile.load("vs1/recovery-verifier.json")
    }

    @Test func acceptedCodesGiveThePublishedVerifiers() throws {
        let entries = try vector["accepted"].array
        var seen = Set<Data>()
        for entry in entries {
            let name = try entry["name"].string
            let verifier = try RecoveryVerifier.derive(
                code: try entry["code"].hex, userId: try entry["user_id"].uuid, recoveryId: try entry["recovery_id"].uuid)
            #expect(verifier == (try entry["verifier"].hex), "\(name)")
            seen.insert(verifier)
        }
        #expect(seen.count == entries.count)
    }

    @Test func codesOfAnotherLengthAreRefused() throws {
        for entry in try vector["refused"].array {
            let name = try entry["name"].string
            #expect(throws: VS1Error.invalidSecret, "\(name)") {
                try RecoveryVerifier.derive(
                    code: try entry["code"].hex, userId: try entry["user_id"].uuid, recoveryId: try entry["recovery_id"].uuid)
            }
        }
    }

    @Test func proofsAreThePublishedOnes() throws {
        for entry in try vector["proofs"].array {
            let name = try entry["name"].string
            let proof = try RecoveryVerifier.proof(
                code: try entry["code"].hex, userId: try entry["user_id"].uuid, recoveryId: try entry["recovery_id"].uuid,
                manifest: try entry["manifest"].hex)
            #expect(proof == (try entry["proof"].hex), "\(name)")
        }
    }

    @Test func refusedProofsDoNotMatch() throws {
        let entries = try vector["refused_proofs"].array
        #expect(entries.count == 3)
        for entry in entries {
            let name = try entry["name"].string
            let proof = try RecoveryVerifier.proof(
                code: try entry["code"].hex, userId: try entry["user_id"].uuid, recoveryId: try entry["recovery_id"].uuid,
                manifest: try entry["manifest"].hex)
            #expect(proof != (try entry["proof"].hex), "\(name)")
        }
    }
}
