import CryptoKit
import Foundation
import Testing
@testable import VitalStreamKit

/// `test/vectors/vs1/key-seal.json`, shared with the server.
struct PhoneKeySealVectorTests {
    private let vector: JSON
    private let rootKey: SymmetricKey

    init() throws {
        vector = try VectorFile.load("vs1/key-seal.json")
        rootKey = SymmetricKey(data: try vector["root_key"].hex)
    }

    @Test func privateKeysSealAndOpenAsPublished() throws {
        for entry in try vector["keys"].array {
            let context = try context(entry)
            let raw = try entry["private_key"].hex
            #expect(context.encoded == (try entry["aad"].hex))
            #expect(try PhoneKeySeal.seal(raw, under: rootKey, context: context, salt: try entry["salt"].hex) == (try entry["sealed"].hex))
            #expect(try open(entry, sealed: try entry["sealed"].hex) == raw)
        }
    }

    @Test func aPrivateKeyThatDoesNotMatchItsPublicKeyIsRefused() throws {
        for entry in try vector["keys"].array {
            let wrong = try entry["sealed_wrong_private"].hex
            #expect(throws: VS1Error.authenticationFailed) { try open(entry, sealed: wrong) }
        }
    }

    @Test func aSealOpensOnlyInItsOwnSlot() throws {
        let entries = try vector["keys"].array
        let sealed = try entries[1]["sealed"].hex
        let user = try entries[1]["user_id"].uuid
        let key = try entries[1]["public_key"].hex
        let others = [
            try KeySealContext.key(userId: UUID(), keyEpoch: 3, target: "sleep", groupEpoch: 7, publicKey: key),
            try KeySealContext.key(userId: user, keyEpoch: 4, target: "sleep", groupEpoch: 7, publicKey: key),
            try KeySealContext.key(userId: user, keyEpoch: 3, target: "vitals", groupEpoch: 7, publicKey: key),
            try KeySealContext.key(userId: user, keyEpoch: 3, target: "sleep", groupEpoch: 8, publicKey: key),
            try KeySealContext.key(userId: user, keyEpoch: 3, target: "sleep", groupEpoch: 7,
                                   publicKey: try entries[0]["public_key"].hex),
        ]
        for other in others {
            #expect(throws: VS1Error.authenticationFailed) { try PhoneKeySeal.open(sealed, under: rootKey, context: other) }
        }
    }

    @Test func damagedSealsAreRefused() throws {
        let entry = try vector["keys"].array[0]
        let context = try context(entry)
        let whole = try entry["sealed"].hex
        var damaged = [Data(whole.dropLast()), whole + Data([0])]
        for index in stride(from: 0, to: whole.count, by: 13) {
            var copy = whole
            copy[index] ^= 1
            damaged.append(copy)
        }
        for sealed in damaged {
            #expect(throws: VS1Error.authenticationFailed) { try PhoneKeySeal.open(sealed, under: rootKey, context: context) }
        }
    }

    @Test func theRecoverySealOpensWithTheCodeOnly() throws {
        let entry = vector["recovery"]
        let code = try RecoveryCode(bytes: try vector["recovery_code"].hex)
        let context = try KeySealContext.recovery(
            userId: try entry["user_id"].uuid, recoveryId: try entry["recovery_id"].uuid,
            keyEpoch: try entry["key_epoch"].int64, identityKey: try entry["identity_public_key"].hex)
        let root = try vector["root_key"].hex
        let sealed = try entry["sealed"].hex
        #expect(context.encoded == (try entry["aad"].hex))
        #expect(try PhoneKeySeal.seal(root, under: code.key, context: context, salt: try entry["salt"].hex) == sealed)
        #expect(try PhoneKeySeal.open(sealed, under: code.key, context: context) == root)
        let wrong = try RecoveryCode(bytes: Data(count: RecoveryCode.size))
        #expect(throws: VS1Error.authenticationFailed) { try PhoneKeySeal.open(sealed, under: wrong.key, context: context) }
    }

    @Test func twoSealsOfOneKeyDiffer() throws {
        let context = try context(try vector["keys"].array[0])
        let secret = try vector["root_key"].hex
        let first = try PhoneKeySeal.seal(secret, under: rootKey, context: context)
        #expect(try PhoneKeySeal.seal(secret, under: rootKey, context: context) != first)
    }

    private func context(_ entry: JSON) throws -> KeySealContext {
        try .key(userId: try entry["user_id"].uuid, keyEpoch: try entry["key_epoch"].int64, target: try entry["target"].string,
                 groupEpoch: try entry["group_epoch"].int64, publicKey: try entry["public_key"].hex)
    }

    private func open(_ entry: JSON, sealed: Data) throws -> Data {
        let publicKey = try entry["public_key"].hex
        let context = try context(entry)
        if try entry["target"].string == KeySealContext.identityTarget {
            return try PhoneKeySeal.openIdentityKey(sealed, rootKey: rootKey, context: context, publicKey: publicKey).rawRepresentation
        }
        return try PhoneKeySeal.openGroupKey(sealed, rootKey: rootKey, context: context, publicKey: publicKey).rawRepresentation
    }
}
