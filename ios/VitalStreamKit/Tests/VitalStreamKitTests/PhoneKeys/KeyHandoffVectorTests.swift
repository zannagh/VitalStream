import CryptoKit
import Foundation
import Testing
@testable import VitalStreamKit

/// `test/vectors/vs1/key-handoff.json`, sealed by the server: the phone opens the published handoff and refuses each
/// refused one for the reason given.
struct KeyHandoffVectorTests {
    private let vector: JSON

    init() throws {
        vector = try VectorFile.load("vs1/key-handoff.json")
    }

    @Test func thePublishedHandoffOpens() throws {
        #expect(try context().hpkeInfo() == (try vector["info"].hex))
        let keys = try open(vector["sealed"])
        #expect(keys.identity.rawRepresentation == (try vector["identity_seed"].hex))
        let groups = try vector["groups"].array
        #expect(keys.groups.count == groups.count)
        for (key, row) in zip(keys.groups, groups) {
            #expect(key.group == (try row["group"].string))
            #expect(key.groupEpoch == (try row["group_epoch"].int64))
            #expect(key.privateKey.rawRepresentation == (try row["private_key"].hex))
        }
    }

    @Test func refusedHandoffsAreRefusedForTheirReason() throws {
        let reasons: [String: KeyHandoffRefusal] = [
            "unreadable": .unreadable, "malformed": .malformed, "identity_mismatch": .identityMismatch,
            "group_mismatch": .groupMismatch,
        ]
        let entries = try vector["refused"].array
        #expect(entries.count == 19)
        for entry in entries {
            let name = try entry["name"].string
            let reason = try #require(reasons[try entry["reason"].string], "\(name)")
            #expect(throws: reason, "\(name)") { try open(entry) }
        }
    }

    private func open(_ sealed: JSON) throws -> KeyHandoffKeys {
        try KeyHandoff.open(
            HPKESealed(encapsulatedKey: try sealed["enc"].hex, ciphertext: try sealed["ciphertext"].hex),
            oneTimeKey: try Curve25519.KeyAgreement.PrivateKey(rawRepresentation: try vector["phone_private_key"].hex),
            context: try context(),
            pinnedIdentityKey: try vector["identity_public_key"].hex,
            currentGroups: try vector["current_groups"].array.map { row in
                ManifestGroupKey(
                    group: try row["group"].string, groupEpoch: try row["group_epoch"].int64,
                    publicKey: try row["public_key"].hex)
            })
    }

    private func context() throws -> KeyHandoffContext {
        KeyHandoffContext(
            userId: try vector["user_id"].uuid, moveId: try vector["move_id"].uuid, oldCounter: try vector["old_counter"].int64,
            oldManifestHash: try vector["old_manifest_hash"].hex)
    }
}
