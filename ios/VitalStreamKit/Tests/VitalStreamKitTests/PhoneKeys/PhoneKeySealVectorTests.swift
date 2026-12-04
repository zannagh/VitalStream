import CryptoKit
import Foundation
import Testing
@testable import VitalStreamKit

/// `test/vectors/vs1/key-seal.json`, shared with the server.
struct PhoneKeySealVectorTests {
    private let vector: JSON

    init() throws {
        vector = try VectorFile.load("vs1/key-seal.json")
    }

    @Test func acceptedSealAndOpenAsPublished() throws {
        let entries = try vector["accepted"].array
        #expect(entries.count == 3)
        for entry in entries {
            let context = try context(entry)
            let plain = try entry["plain"].hex
            let sealed = try entry["sealed"].hex
            #expect(context.encoded == (try entry["aad"].hex))
            #expect(try PhoneKeySeal.seal(plain, under: try secret(entry), context: context, salt: try entry["salt"].hex) == sealed)
            #expect(try PhoneKeySeal.open(sealed, under: try secret(entry), context: context) == plain)
        }
    }

    @Test func refusedDoNotOpen() throws {
        let entries = try vector["refused"].array
        #expect(entries.count == 21)
        for entry in entries {
            let name = try entry["name"].string
            let context = try context(entry)
            let sealed = try entry["sealed"].hex
            let secret = try secret(entry)
            #expect(throws: VS1Error.self, "\(name)") { try PhoneKeySeal.open(sealed, under: secret, context: context) }
        }
    }

    @Test func whatDoesNotBelongInASlotIsNotSealed() throws {
        let wrong = try vector["wrong_private_key"].hex
        for entry in try vector["accepted"].array {
            let context = try context(entry)
            let secret = try secret(entry)
            let plain = try entry["plain"].hex
            let isKey = try entry["kind"].string == "key"
            if isKey {
                #expect(throws: VS1Error.self) { try PhoneKeySeal.seal(wrong, under: secret, context: context) }
            }
            let otherLength = SymmetricKey(data: Data(count: isKey ? 20 : 32))
            #expect(throws: VS1Error.self) { try PhoneKeySeal.seal(plain, under: otherLength, context: context) }
            #expect(throws: VS1Error.self) { try PhoneKeySeal.seal(plain.dropLast(), under: secret, context: context) }
        }
    }

    @Test func twoSealsOfOneKeyDiffer() throws {
        let entry = try vector["accepted"].array[0]
        let context = try context(entry)
        let first = try PhoneKeySeal.seal(try entry["plain"].hex, under: try secret(entry), context: context)
        #expect(try PhoneKeySeal.seal(try entry["plain"].hex, under: try secret(entry), context: context) != first)
    }

    private func secret(_ entry: JSON) throws -> SymmetricKey {
        SymmetricKey(data: try entry["secret"].hex)
    }

    private func context(_ entry: JSON) throws -> KeySealContext {
        let user = try entry["user_id"].uuid
        let epoch = try entry["key_epoch"].int64
        let key = try entry["public_key"].hex
        if try entry["kind"].string == "key" {
            return try .key(userId: user, keyEpoch: epoch, target: try entry["target"].string,
                            groupEpoch: try entry["group_epoch"].int64, publicKey: key)
        }
        return try .recovery(userId: user, recoveryId: try entry["recovery_id"].uuid, keyEpoch: epoch, identityKey: key)
    }
}
