import CryptoKit
import Foundation
import Testing
@testable import VitalStreamKit

/// `test/vectors/vs1/write-item.json`: payload hash, signed message and the queue-signing key's signature.
struct WriteItemVectorTests {
    private let vector: JSON

    init() throws {
        vector = try VectorFile.load("vs1/write-item.json")
    }

    @Test func theQueueSigningKeyMatchesItsSeed() throws {
        let key = try Curve25519.Signing.PrivateKey(rawRepresentation: try vector["qsk_seed"].hex)
        #expect(key.publicKey.rawRepresentation == (try vector["qsk_public"].hex))
    }

    @Test func everyCaseMatchesAndVerifies() throws {
        let cases = try vector["cases"].array
        #expect(cases.count == 2)
        let hash = WriteItemSignature.payloadHash(encapsulatedKey: try vector["hpke_enc"].hex,
                                                  ciphertext: try vector["ciphertext"].hex)
        let qsk = try vector["qsk_public"].hex
        for item in cases {
            #expect(hash == (try item["payload_hash"].hex))
            let writeItem = try Self.item(item, payloadHash: hash)
            #expect(try WriteItemSignature.message(for: writeItem) == (try item["message"].hex))
            #expect(WriteItemSignature.isValid(try item["signature"].hex, for: writeItem, queueSigningKey: qsk))
        }
    }

    @Test func anyChangedFieldFailsVerification() throws {
        let item = try vector["cases"].array[0]
        let qsk = try vector["qsk_public"].hex
        let signature = try item["signature"].hex
        let good = try Self.item(item, payloadHash: try item["payload_hash"].hex)
        let changed = [
            Self.copy(good, deviceId: UUID()),
            Self.copy(good, userId: UUID()),
            Self.copy(good, operation: "delete"),
            Self.copy(good, tier: "restricted"),
            Self.copy(good, confirmation: "auto"),
            Self.copy(good, expiresAtMs: good.expiresAtMs + 1),
            Self.copy(good, payloadHash: Data(count: 32)),
        ]
        for other in changed {
            #expect(!WriteItemSignature.isValid(signature, for: other, queueSigningKey: qsk))
        }
        var flipped = signature
        flipped[10] ^= 0x01
        #expect(!WriteItemSignature.isValid(flipped, for: good, queueSigningKey: qsk))
        let otherKey = Curve25519.Signing.PrivateKey().publicKey.rawRepresentation
        #expect(!WriteItemSignature.isValid(signature, for: good, queueSigningKey: otherKey))
    }

    @Test func unknownValuesAreRefused() throws {
        let item = try vector["cases"].array[0]
        let good = try Self.item(item, payloadHash: try item["payload_hash"].hex)
        for other in [Self.copy(good, operation: "update"), Self.copy(good, tier: "blocked"),
                      Self.copy(good, confirmation: "never"), Self.copy(good, payloadHash: Data(count: 31))] {
            #expect(throws: VS1Error.invalidField) { try WriteItemSignature.message(for: other) }
        }
    }

    private static func item(_ json: JSON, payloadHash: Data) throws -> WriteItem {
        WriteItem(
            writeId: try json["write_id"].uuid,
            userId: try json["user_id"].uuid,
            deviceId: try json["device_id"].uuid,
            credentialId: try json["credential_id"].uuid,
            operation: try json["op"].string,
            type: try json["type"].string,
            tier: try json["tier"].string,
            confirmation: try json["confirmation"].string,
            payloadHash: payloadHash,
            expiresAtMs: try json["expires_at_ms"].int64
        )
    }

    private static func copy(
        _ item: WriteItem,
        userId: UUID? = nil,
        deviceId: UUID? = nil,
        operation: String? = nil,
        tier: String? = nil,
        confirmation: String? = nil,
        payloadHash: Data? = nil,
        expiresAtMs: Int64? = nil
    ) -> WriteItem {
        WriteItem(
            writeId: item.writeId,
            userId: userId ?? item.userId,
            deviceId: deviceId ?? item.deviceId,
            credentialId: item.credentialId,
            operation: operation ?? item.operation,
            type: item.type,
            tier: tier ?? item.tier,
            confirmation: confirmation ?? item.confirmation,
            payloadHash: payloadHash ?? item.payloadHash,
            expiresAtMs: expiresAtMs ?? item.expiresAtMs
        )
    }
}
