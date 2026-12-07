import CryptoKit
import Foundation
@testable import VitalStreamKit

/// A server for the move: its manifest from `FakeSyncServer`, the handoff of its keys sealed as the server seals them, one
/// sealed record per group for the test read, and the completion recorded.
final class FakeMoveServer: DeviceRequesting {
    let base: FakeSyncServer
    let damaged = Locked(false)
    let completions = Locked([Data]())

    init(_ base: FakeSyncServer) {
        self.base = base
    }

    func send(_ path: String, method: String, body: Data?) async throws -> Data {
        if path == "sync/v1/phone-move/handoff" {
            return try handoff(try JSONDecoder().decode(Request.self, from: body ?? Data()))
        }
        if path.hasPrefix("sync/v1/phone-move/samples") {
            return try samples()
        }
        if path == "sync/v1/phone-move/complete" {
            completions.withLock { $0.append(body ?? Data()) }
            return Data(#"{"counter":2,"hash":"AA=="}"#.utf8)
        }
        return try await base.send(path, method: method, body: body)
    }

    private struct Request: Decodable {
        let moveId: UUID
        let publicKey: Data
    }

    private func handoff(_ request: Request) throws -> Data {
        let keys = base.state.withLock { $0.keys }
        let signed = try base.signed(keys.manifest(counter: 1, groupEpoch: 1), keys: keys)
        let list = try CanonWriter.encode { writer in
            for name in keys.groups.keys.sorted() {
                try writer.add(name)
                try writer.add(Int64(1))
                try writer.add(keys.groups[name]!.rawRepresentation)
            }
        }
        let payload = try CanonWriter.encode { writer in
            try writer.add(keys.identity.rawRepresentation)
            try writer.add(list)
        }
        let context = KeyHandoffContext(
            userId: FakeSyncServer.userId, moveId: request.moveId, oldCounter: 1,
            oldManifestHash: Data(SHA256.hash(data: signed)))
        let sealed = try VS1HPKE.seal(
            payload, to: try Curve25519.KeyAgreement.PublicKey(rawRepresentation: request.publicKey),
            info: try context.hpkeInfo())
        return try JSONSerialization.data(withJSONObject: [
            "enc": sealed.encapsulatedKey.base64EncodedString(), "ciphertext": sealed.ciphertext.base64EncodedString(),
        ])
    }

    private func samples() throws -> Data {
        let keys = base.state.withLock { $0.keys }
        let types = ["activity": "HKQuantityTypeIdentifierStepCount", "vitals": "HKQuantityTypeIdentifierHeartRate"]
        var epochs: [[String: Any]] = []
        var records: [[String: Any]] = []
        for name in keys.groups.keys.sorted() {
            epochs.append(["group": name, "groupEpoch": 1])
            records.append(try record(name, type: types[name]!, groupKey: keys.groups[name]!.publicKey))
        }
        return try JSONSerialization.data(withJSONObject: ["epochs": epochs, "records": records])
    }

    private func record(_ group: String, type: String, groupKey: Curve25519.KeyAgreement.PublicKey) throws -> [String: Any] {
        let (uuid, source) = (UUID(), UUID())
        let context = DataKeyContext(userId: FakeSyncServer.userId, group: group, groupEpoch: 1)
        let (dataKey, sealedKey) = try DataKeySealer.create(groupKey: groupKey, context: context)
        let aad = SampleAAD(
            userId: FakeSyncServer.userId, sampleUUID: uuid, type: type, startMicros: 1000, endMicros: 2000, sourceId: source,
            payloadVersion: 1)
        var sealed = try SamplePayloadCipher.seal(Data("{}".utf8), aad: aad, dataKey: dataKey)
        if damaged.withLock({ $0 }) {
            sealed[sealed.count - 1] ^= 1
        }
        return [
            "uuid": uuid.uuidString.lowercased(), "type": type, "group": group, "groupEpoch": 1, "startUs": 1000, "endUs": 2000,
            "sourceId": source.uuidString.lowercased(), "payloadVersion": 1,
            "nonce": sealed.prefix(12).base64EncodedString(), "ciphertext": sealed.dropFirst(12).base64EncodedString(),
            "enc": sealedKey.encapsulatedKey.base64EncodedString(), "wrapped": sealedKey.wrappedKey.base64EncodedString(),
            "commitTag": sealedKey.commitTag.base64EncodedString(),
        ]
    }
}
