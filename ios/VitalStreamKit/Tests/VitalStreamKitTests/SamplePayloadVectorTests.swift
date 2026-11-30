import CryptoKit
import Foundation
import Testing
@testable import VitalStreamKit

/// `test/vectors/vs1/sample-payload.json`: AAD bytes, sealing with the vector's nonce, opening, and every refusal.
struct SamplePayloadVectorTests {
    private let vector: JSON
    private let dataKey: DataKey

    init() throws {
        vector = try VectorFile.load("vs1/sample-payload.json")
        let fields = vector["context"]
        let context = DataKeyContext(userId: try fields["user_id"].uuid, group: try fields["group"].string,
                                     groupEpoch: try fields["group_epoch"].int64)
        dataKey = try DataKey(key: SymmetricKey(data: try vector["data_key"].hex), context: context)
    }

    @Test func theCommitTagIsTheDataKeys() throws {
        #expect(dataKey.commitTag == (try vector["data_key_commit_tag"].hex))
    }

    @Test func okCasesMatchByteForByte() throws {
        let cases = try vector["cases"].array.filter { try $0["expect"].string == "ok" }
        #expect(cases.count == 3)
        for item in cases {
            let name = try item["name"].string
            let aad = try Self.aad(item["aad"])
            let encoded = try aad.encoded(group: dataKey.context.group, dataKeyCommitTag: dataKey.commitTag)
            #expect(encoded == (try item["aad_encoded"].hex), "\(name)")
            let payload = Data(try item["payload_utf8"].string.utf8)
            let nonce = try ChaChaPoly.Nonce(data: try item["nonce"].hex)
            let sealed = try SamplePayloadCipher.seal(payload, aad: aad, dataKey: dataKey, nonce: nonce)
            #expect(sealed == (try item["sealed"].hex), "\(name)")
            #expect(try SamplePayloadCipher.open(try item["sealed"].hex, aad: aad, dataKey: dataKey) == payload, "\(name)")
        }
    }

    @Test func failCasesDoNotOpen() throws {
        let cases = try vector["cases"].array.filter { try $0["expect"].string == "fail" }
        #expect(cases.count == 6)
        for item in cases {
            let name = try item["name"].string
            let aad = try Self.aad(item["aad"])
            #expect(throws: VS1Error.self, "\(name)") {
                try SamplePayloadCipher.open(try item["sealed"].hex, aad: aad, dataKey: dataKey)
            }
        }
    }

    @Test func anotherUserIsRefusedBeforeDecryption() throws {
        let item = try vector["cases"].array[0]
        let good = try Self.aad(item["aad"])
        let other = SampleAAD(userId: UUID(), sampleUUID: good.sampleUUID, type: good.type, startMicros: good.startMicros,
                              endMicros: good.endMicros, sourceId: good.sourceId, payloadVersion: good.payloadVersion)
        #expect(throws: VS1Error.wrongUserOrGroup) {
            try SamplePayloadCipher.open(try item["sealed"].hex, aad: other, dataKey: dataKey)
        }
        #expect(throws: VS1Error.wrongUserOrGroup) { try SamplePayloadCipher.seal(Data(), aad: other, dataKey: dataKey) }
    }

    @Test func randomNonceSealsRoundTrip() throws {
        let aad = try Self.aad(try vector["cases"].array[0]["aad"])
        let payload = Data(#"{"v":1,"synthetic":true}"#.utf8)
        let first = try SamplePayloadCipher.seal(payload, aad: aad, dataKey: dataKey)
        let second = try SamplePayloadCipher.seal(payload, aad: aad, dataKey: dataKey)
        #expect(first.prefix(12) != second.prefix(12))
        #expect(first.count == 12 + 64 + 16)
        #expect(try SamplePayloadCipher.open(first, aad: aad, dataKey: dataKey) == payload)
    }

    static func aad(_ fields: JSON) throws -> SampleAAD {
        SampleAAD(
            userId: try fields["user_id"].uuid,
            sampleUUID: try fields["sample_uuid"].uuid,
            type: try fields["type"].string,
            startMicros: try fields["start_us"].int64,
            endMicros: try fields["end_us"].int64,
            sourceId: try fields["source_id"].uuid,
            payloadVersion: Int32(try fields["payload_version"].int64)
        )
    }
}
