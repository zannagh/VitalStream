import CryptoKit
import Foundation
import Testing
@testable import VitalStreamKit

/// `test/vectors/vs1/data-key.json`: HPKE `info`, opening the sealed data key and its commitment tag.
struct DataKeyVectorTests {
    private let vector: JSON
    private let context: DataKeyContext
    private let groupKey: Curve25519.KeyAgreement.PrivateKey

    init() throws {
        vector = try VectorFile.load("vs1/data-key.json")
        let fields = vector["context"]
        context = DataKeyContext(userId: try fields["user_id"].uuid, group: try fields["group"].string,
                                 groupEpoch: try fields["group_epoch"].int64)
        groupKey = try Curve25519.KeyAgreement.PrivateKey(rawRepresentation: try vector["group_private_key"].hex)
    }

    @Test func keysAndInfoMatch() throws {
        #expect(groupKey.publicKey.rawRepresentation == (try vector["group_public_key"].hex))
        let ephemeral = try Curve25519.KeyAgreement.PrivateKey(rawRepresentation: try vector["ephemeral_private_key"].hex)
        #expect(ephemeral.publicKey.rawRepresentation == (try vector["enc"].hex))
        #expect(try context.hpkeInfo() == (try vector["info"].hex))
    }

    @Test func theSealedKeyOpensToTheVectorKey() throws {
        let dataKey = try DataKeySealer.open(try sealed(), groupKey: groupKey, context: context)
        #expect(dataKey.key.withUnsafeBytes { Data($0) } == (try vector["data_key"].hex))
        #expect(dataKey.commitTag == (try vector["commit_tag"].hex))
    }

    @Test func theCommitmentTagMatches() throws {
        let key = SymmetricKey(data: try vector["data_key"].hex)
        #expect(try KeyCommitment.tag(for: key) == (try vector["commit_tag"].hex))
        #expect(try KeyCommitment.verify(try vector["commit_tag"].hex, for: key))
    }

    @Test func aWrongCommitmentTagIsRefused() throws {
        let good = try sealed()
        var tag = good.commitTag
        tag[0] ^= 1
        let altered = SealedDataKey(encapsulatedKey: good.encapsulatedKey, wrappedKey: good.wrappedKey, commitTag: tag)
        #expect(throws: VS1Error.commitmentMismatch) {
            try DataKeySealer.open(altered, groupKey: groupKey, context: context)
        }
    }

    @Test func anotherContextDoesNotOpen() throws {
        let others = [
            DataKeyContext(userId: UUID(), group: context.group, groupEpoch: context.groupEpoch),
            DataKeyContext(userId: context.userId, group: "sleep", groupEpoch: context.groupEpoch),
            DataKeyContext(userId: context.userId, group: context.group, groupEpoch: context.groupEpoch + 1),
        ]
        for other in others {
            #expect(throws: VS1Error.authenticationFailed) {
                try DataKeySealer.open(try sealed(), groupKey: groupKey, context: other)
            }
        }
        let unknown = DataKeyContext(userId: context.userId, group: "unknown", groupEpoch: 1)
        #expect(throws: VS1Error.unknownGroup) { try DataKeySealer.open(try sealed(), groupKey: groupKey, context: unknown) }
    }

    @Test func aCreatedKeyOpensWithTheGroupKey() throws {
        let created = try DataKeySealer.create(groupKey: groupKey.publicKey, context: context)
        let opened = try DataKeySealer.open(created.sealed, groupKey: groupKey, context: context)
        #expect(opened.commitTag == created.dataKey.commitTag)
        #expect(opened.key == created.dataKey.key)
    }

    private func sealed() throws -> SealedDataKey {
        SealedDataKey(encapsulatedKey: try vector["enc"].hex, wrappedKey: try vector["wrapped_key"].hex,
                      commitTag: try vector["commit_tag"].hex)
    }
}
