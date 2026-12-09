import CryptoKit
import Foundation
@testable import VitalStreamKit

/// A phone, its queue-signing key and a way to make signed, sealed queue items (what the server does).
struct WriteFixture {
    static let credential = UUID(uuidString: "c0c0c0c0-9999-4888-a777-666655554444")!
    static let now = Date(timeIntervalSince1970: 1_800_000_000)

    let deviceKey = Curve25519.KeyAgreement.PrivateKey()
    let qsk = Curve25519.Signing.PrivateKey()
    let context: WriteContext

    init() {
        context = WriteContext(
            userId: UUID(), deviceId: UUID(), queueSigningKey: qsk.publicKey.rawRepresentation)
    }

    var verifier: WriteVerifier {
        WriteVerifier(deviceKey: { [deviceKey] in deviceKey }, now: { Self.now })
    }

    struct Spec {
        var id = UUID()
        var op = "create"
        var type = "HKQuantityTypeIdentifierBodyMass"
        var tier = "standard"
        var confirmation = "first_use"
        var credential = WriteFixture.credential
        var value: Double? = 80
        var unit: String? = "kg"
        var startOffset: TimeInterval = -60
        var sample: UUID?
        /// As the payload carries it: 0 or 1.
        var cycleStart: Int?
        var expiresAtMs = Int64(WriteFixture.now.timeIntervalSince1970 * 1000) + 3_600_000
        var payloadType: String?
        var payloadWriteId: UUID?
        /// The client's idempotency key, which the server puts in every payload.
        var idempotencyKey: String?
    }

    func item(_ spec: Spec = Spec(), signedFor: WriteContext? = nil) throws -> QueuedWrite {
        let target = signedFor ?? context
        let start = Int64((Self.now.timeIntervalSince1970 + spec.startOffset) * 1_000_000)
        var json: [String: Any] = [
            "v": 1, "writeId": (spec.payloadWriteId ?? spec.id).uuidString, "op": spec.op,
            "type": spec.payloadType ?? spec.type, "consumer": "Test consumer",
            "credentialId": spec.credential.uuidString,
        ]
        if let key = spec.idempotencyKey {
            json["idempotencyKey"] = key
        }
        if spec.op == "create" {
            json["startUs"] = start
            json["endUs"] = start
            json["value"] = spec.value
            json["unit"] = spec.unit
            json["cycleStart"] = spec.cycleStart
        } else {
            json["sampleUuid"] = (spec.sample ?? UUID()).uuidString
        }
        let plain = PayloadPadding.pad(try JSONSerialization.data(withJSONObject: json))
        let seal = DeviceSealContext(userId: target.userId, deviceId: target.deviceId, itemId: spec.id)
        let sealed = try VS1HPKE.seal(
            plain, to: deviceKey.publicKey, info: try seal.hpkeInfo())
        let signed = WriteItem(
            writeId: spec.id, userId: target.userId, deviceId: target.deviceId, credentialId: spec.credential,
            operation: spec.op, type: spec.type, tier: spec.tier, confirmation: spec.confirmation,
            payloadHash: WriteItemSignature.payloadHash(
                encapsulatedKey: sealed.encapsulatedKey, ciphertext: sealed.ciphertext),
            expiresAtMs: spec.expiresAtMs)
        return QueuedWrite(
            id: spec.id, credentialId: spec.credential, operation: spec.op, type: spec.type, tier: spec.tier,
            confirmation: spec.confirmation, expiresAtMs: spec.expiresAtMs, hpkeEnc: sealed.encapsulatedKey,
            ciphertext: sealed.ciphertext,
            signature: try qsk.signature(for: try WriteItemSignature.message(for: signed)))
    }
}
