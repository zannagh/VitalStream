import CryptoKit
import Foundation
import Testing
@testable import VitalStreamKit

/// Under phone keys the phone takes a write only with a write grant it signed and lists, covering the type's group, and the
/// client's signature over the write as the phone decrypted it; and the same signed write only once.
struct ClientWriteCheckTests {
    private let fixture = WriteFixture()
    private let identity = Curve25519.Signing.PrivateKey()
    private let client = Curve25519.Signing.PrivateKey()
    private let key = "weigh-in-1"
    private static let nowMs = Int64(WriteFixture.now.timeIntervalSince1970 * 1000)

    @Test func aSignedWriteUnderAListedWriteGrantIsTaken() throws {
        let (grant, trust) = try grant()
        let write = try verify(try signedItem(grant: grant), trust: trust)
        #expect(write.clientKey == "\(WriteFixture.credential.uuidString)/\(key)")
        #expect(write.clientKeyUntilMs == Self.nowMs + WriteVerifier.longestLife)
    }

    @Test func aWriteWithoutTheClientsSignatureIsRefused() throws {
        let (_, trust) = try grant()
        let plain = try fixture.item(spec())
        #expect(throws: WriteRejection.badSignature) { try verify(plain, trust: trust) }
    }

    @Test func aSignatureByAnotherKeyOrTooOldIsRefused() throws {
        let (grant, trust) = try grant()
        let stranger = try signedItem(grant: grant, signer: Curve25519.Signing.PrivateKey())
        #expect(throws: WriteRejection.badSignature) { try verify(stranger, trust: trust) }
        let old = try signedItem(grant: grant, signedAtMs: Self.nowMs - WriteVerifier.longestLife - 1)
        #expect(throws: WriteRejection.badSignature) { try verify(old, trust: trust) }
    }

    @Test func aPayloadForAnotherCredentialIsRefusedBeforeTheSignature() throws {
        let (grant, trust) = try grant()
        let item = try signedItem(grant: grant)
        var other = spec()
        other.credential = UUID()
        let otherItem = try fixture.item(other)
        let payload = try WritePayload.decode(try PayloadPadding.unpad(try DeviceSeal.open(
            HPKESealed(encapsulatedKey: otherItem.hpkeEnc, ciphertext: otherItem.ciphertext),
            deviceKey: fixture.deviceKey, context: DeviceSealContext(userId: fixture.context.userId, deviceId: fixture.context.deviceId, itemId: other.id))))
        #expect(payload.credentialId != item.credentialId)
        #expect(throws: WriteRejection.badSignature) {
            try ClientWriteCheck.check(item, payload: payload, userId: fixture.context.userId, trust: trust, nowMs: Self.nowMs)
        }
    }

    @Test func aGrantThatIsNotListedReadsOrCoversAnotherGroupIsRefused() throws {
        let (grant, trust) = try grant()
        let unlisted = PhoneWriteTrust(identityKey: trust.identityKey, keyEpoch: trust.keyEpoch, grants: [])
        #expect(throws: WriteRejection.notAllowed) { try verify(try signedItem(grant: grant), trust: unlisted) }
        let (readGrant, readTrust) = try self.grant(access: BrowserGrant.access, receiver: Curve25519.KeyAgreement.PrivateKey().publicKey.rawRepresentation)
        #expect(throws: WriteRejection.notAllowed) { try verify(try signedItem(grant: readGrant), trust: readTrust) }
        let (vitals, vitalsTrust) = try self.grant(group: "vitals")
        #expect(throws: WriteRejection.notAllowed) { try verify(try signedItem(grant: vitals), trust: vitalsTrust) }
    }

    @Test func theLedgerRemembersAClientWriteUntilItCouldNoLongerApply() throws {
        var state = WriteLedgerState()
        state.clientWrites["c/k"] = 10
        state.prune(nowMs: 9)
        #expect(state.clientWrites["c/k"] == 10)
        state.prune(nowMs: 10)
        #expect(state.clientWrites.isEmpty)
        let older = Data(#"{"entries":[],"confirmed":[],"applied":[],"autoApplied":[]}"#.utf8)
        let decoded = try JSONDecoder().decode(WriteLedgerState.self, from: older)
        #expect(decoded.clientWrites.isEmpty)
    }

    private func spec() -> WriteFixture.Spec {
        var spec = WriteFixture.Spec()
        spec.idempotencyKey = key
        return spec
    }

    private func grant(
        access: String = CredentialGrant.writeAccess, receiver: Data? = nil, group: String = "body"
    ) throws -> (Data, PhoneWriteTrust) {
        let grant = CredentialGrant(
            userId: fixture.context.userId, grantId: UUID(), keyEpoch: 3, receiverKey: receiver ?? client.publicKey.rawRepresentation,
            groups: [ManifestGroupKey(group: group, groupEpoch: 1, publicKey: Data())], credentialId: WriteFixture.credential,
            issuedAtMs: Self.nowMs - 1000, expiresAtMs: Self.nowMs + 30 * 86_400_000, access: access)
        let signed = try grant.signed(by: identity)
        let listed = ManifestGrant(grantId: grant.grantId, hash: Data(SHA256.hash(data: signed)))
        return (signed, PhoneWriteTrust(identityKey: identity.publicKey.rawRepresentation, keyEpoch: 3, grants: [listed]))
    }

    private func signedItem(grant: Data, signer: Curve25519.Signing.PrivateKey? = nil, signedAtMs: Int64 = nowMs) throws -> QueuedWrite {
        let spec = spec()
        let item = try fixture.item(spec)
        let startUs = Int64((WriteFixture.now.timeIntervalSince1970 + spec.startOffset) * 1_000_000)
        let message = try #require(ClientWriteSignature.createMessage(
            userId: fixture.context.userId, credentialId: WriteFixture.credential, idempotencyKey: key, type: spec.type,
            startUs: startUs, endUs: startUs, value: 80, unit: "kg", cycleStart: nil, signedAtMs: signedAtMs))
        let signature = try (signer ?? client).signature(for: message)
        return QueuedWrite(
            id: item.id, credentialId: item.credentialId, operation: item.operation, type: item.type, tier: item.tier,
            confirmation: item.confirmation, expiresAtMs: item.expiresAtMs, hpkeEnc: item.hpkeEnc, ciphertext: item.ciphertext,
            signature: item.signature, clientSignature: signature, clientSignedAtMs: signedAtMs, clientGrant: grant)
    }

    private func verify(_ item: QueuedWrite, trust: PhoneWriteTrust) throws -> VerifiedWrite {
        let context = WriteContext(
            userId: fixture.context.userId, deviceId: fixture.context.deviceId, queueSigningKey: fixture.context.queueSigningKey,
            phoneGrants: trust)
        return try fixture.verifier.verify(item, context: context) { _, _, _ in false }
    }
}
