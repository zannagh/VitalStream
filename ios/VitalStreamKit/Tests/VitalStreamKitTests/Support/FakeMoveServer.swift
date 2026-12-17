import CryptoKit
import Foundation
@testable import VitalStreamKit

/// A server for the move: its manifest from `FakeSyncServer` (with whether the account may move), the handoff of its keys
/// sealed as the server seals them, one sealed record per group for the test read, the completion recorded, and the head
/// it names after a completion. `reply` decides what the completion answers.
final class FakeMoveServer: DeviceRequesting {
    enum Reply {
        /// Stored and answered.
        case stored
        /// Stored, but the answer is lost.
        case lost
        /// Not stored, and the request fails.
        case failed
    }

    let base: FakeSyncServer
    let damaged = Locked(false)
    let allowed = Locked(true)
    let reply = Locked(Reply.stored)
    let completions = Locked([Data]())
    /// The hash of the change 2 the server stored, if any.
    let head = Locked<Data?>(nil)
    /// What `GET /sync/v1/credential-grants` answers (JSON), and what the phone posted to it and to the phone manifests.
    let credentials = Locked(Data("[]".utf8))
    let grantUploads = Locked([Data]())
    /// Whether the next grant upload fails before the server takes it.
    let failNextGrantUpload = Locked(false)
    /// How the server refuses the next grant upload: the intake's reason (409 with one), or a status without it.
    let refuseNextGrantUpload = Locked<FakeRefusal?>(nil)
    let manifestUploads = Locked([Data]())
    /// What the phone posted to the phone manifest's seals, and whether the next manifest upload's reply is lost.
    let sealUploads = Locked([Data]())
    let loseNextManifestReply = Locked(false)
    /// The status the next seal upload is refused with, before anything of it is stored.
    let refuseNextSeals = Locked<Int?>(nil)
    /// How the next manifest upload is refused: a status before the intake runs (the middleware, a proxy), or the intake's
    /// own reason, which it gives only when the upload holds a manifest it has not stored (else it answers 200).
    let refuseNextManifest = Locked<FakeRefusal?>(nil)
    /// The status every head read answers with while set (a 404 for a head the anchor does not vouch for, say).
    let refuseHeadReads = Locked<Int?>(nil)
    /// The seals the server holds, by group (`FakeMoveServer+ManifestIntake`); the manifests it stored, and what the newest lists.
    let heldSeals = Locked([String: PhoneMoveSeal]())
    let storedManifests = Locked([Data]())
    let listedGroups = Locked<[ManifestGroupKey]?>(nil)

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
            return try complete(body ?? Data())
        }
        if path == "sync/v1/credential-grants" {
            return try credentialGrants(method, body, readingRefusal: false)
        }
        if path == "sync/v1/phone-manifest/seals" {
            return try takeSeals(body ?? Data())
        }
        if path == "sync/v1/phone-manifest" {
            return try takeManifests(body ?? Data(), readingRefusal: false)
        }
        if path == "sync/v1/phone-move/head" {
            if let status = refuseHeadReads.withLock({ $0 }) {
                throw FakeRefusal.surfaced(status)
            }
            guard let hash = head.withLock({ $0 }) else {
                throw FakeRefusal.surfaced(404)
            }
            return try JSONSerialization.data(withJSONObject: ["counter": 2, "hash": hash.base64EncodedString()])
        }
        let answer = try await base.send(path, method: method, body: body)
        guard path == "sync/v1/manifest" else {
            return answer
        }
        var envelope = try JSONDecoder().decode(ManifestEnvelope.self, from: answer)
        envelope.phoneMoveAllowed = allowed.withLock { $0 }
        return try JSONEncoder().encode(envelope)
    }

    func sendReadingRefusal(_ path: String, method: String, body: Data?) async throws -> Data {
        if path == "sync/v1/credential-grants" {
            return try credentialGrants(method, body, readingRefusal: true)
        }
        guard path == "sync/v1/phone-manifest" else {
            return try await send(path, method: method, body: body)
        }
        return try takeManifests(body ?? Data(), readingRefusal: true)
    }

    private func credentialGrants(_ method: String, _ body: Data?, readingRefusal: Bool) throws -> Data {
        if method == "GET" {
            return credentials.withLock { $0 }
        }
        if failNextGrantUpload.withLock({ fail in defer { fail = false }; return fail }) {
            throw URLError(.networkConnectionLost)
        }
        if let refusal = refuseNextGrantUpload.withLock({ refuse in defer { refuse = nil }; return refuse }) {
            throw refusal.surfaced(readingRefusal: readingRefusal)
        }
        grantUploads.withLock { $0.append(body ?? Data()) }
        return Data()
    }

    private func complete(_ body: Data) throws -> Data {
        completions.withLock { $0.append(body) }
        let reply = reply.withLock { $0 }
        guard reply != .failed else {
            throw URLError(.networkConnectionLost)
        }
        let fields = try JSONSerialization.jsonObject(with: body) as? [String: Any]
        let manifest = Data(base64Encoded: fields?["manifest"] as? String ?? "") ?? Data()
        let hash = Data(SHA256.hash(data: manifest))
        head.withLock { $0 = hash }
        guard reply == .stored else {
            throw URLError(.networkConnectionLost)
        }
        return try JSONSerialization.data(withJSONObject: ["counter": 2, "hash": hash.base64EncodedString()])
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
