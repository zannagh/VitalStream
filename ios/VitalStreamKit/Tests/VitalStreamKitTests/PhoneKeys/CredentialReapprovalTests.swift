import CryptoKit
import Foundation
import Testing
@testable import VitalStreamKit

/// After a move, the phone re-approves an API key the server lists: a grant for exactly that key, listed in a change 0
/// manifest sent first, and each group key wrapped so that only the key's owner opens it.
final class CredentialReapprovalTests {
    private let fixture: SyncFixture
    private let server: FakeMoveServer
    private let folder = SlotFolder()
    private let deviceKey = P256.KeyAgreement.PrivateKey()
    private let receiver = Curve25519.KeyAgreement.PrivateKey()
    private let credentialId = UUID()

    init() throws {
        fixture = try SyncFixture()
        server = FakeMoveServer(fixture.server)
    }

    deinit {
        folder.remove()
    }

    @Test func aReapprovalSignsAGrantForTheListedKey_ListsItInAChange0_AndWrapsEachGroupKeyToIt() async throws {
        let (prepared, slots, store) = try await moved()
        let pin = try confirmedPin(slots)
        list(groups: ["activity", "vitals"])
        let reapproval = CredentialReapproval(device: server, userId: FakeSyncServer.userId)
        let entry = try #require(try await reapproval.list().first)
        #expect(entry.isWaiting && entry.pausedFor == "move")
        #expect(try entry.words() == (try FingerprintWords.words(for: Fingerprint.of(receiver.publicKey.rawRepresentation, role: .apiReceiver))))

        try await approveSayingYes(reapproval, entry, try store.heldKeys(pin: pin, opener: .software(deviceKey)), slots)

        let upload = try object(server.grantUploads.withLock { $0.first })
        let signedGrant = try bytes(upload["grant"])
        let grant = try CredentialGrant.verify(signedGrant, userId: FakeSyncServer.userId, identityKey: pin.identityKey, nowMs: nowMs)
        #expect(grant.credentialId == credentialId && grant.receiverKey == receiver.publicKey.rawRepresentation)
        #expect(grant.keyEpoch == pin.keyEpoch && grant.groups.map(\.group) == ["activity", "vitals"])

        let sent = try object(server.manifestUploads.withLock { $0.last })
        let change0 = try SignedPhoneManifest(parsing: try bytes((sent["manifests"] as? [Any])?.last)).manifest
        #expect(change0.change == .none && change0.counter == pin.counter + 1)
        #expect(change0.grants.contains(ManifestGrant(grantId: grant.grantId, hash: Data(SHA256.hash(data: signedGrant)))))
        #expect(try slots.update(FakeSyncServer.userId) { $0.unconfirmed }.isEmpty)

        let wraps = try #require(upload["wraps"] as? [[String: Any]])
        #expect(wraps.count == 2)
        for wrap in wraps {
            let group = try #require(wrap["group"] as? String)
            let epoch = Int64(try #require(wrap["groupEpoch"] as? Int))
            let wrapId = try #require((wrap["wrapId"] as? String).flatMap(UUID.init(uuidString:)))
            let info = try BrowserGrantWrap.info(
                userId: FakeSyncServer.userId, wrapId: wrapId, grantId: credentialId, keyEpoch: grant.keyEpoch, group: group, groupEpoch: epoch)
            let sealed = HPKESealed(encapsulatedKey: try bytes(wrap["enc"]), ciphertext: try bytes(wrap["ciphertext"]))
            let expected = try #require(prepared.plan.keys.groups.first { $0.group == group && $0.groupEpoch == epoch })
            #expect(try VS1HPKE.open(sealed, with: receiver, info: info) == expected.privateKey.rawRepresentation)
        }
    }

    @Test func aKeyThatNeedsAGroupThePhoneDoesNotList_IsRefusedBeforeAnythingIsSent() async throws {
        let (_, slots, store) = try await moved()
        list(groups: ["sleep"])
        let reapproval = CredentialReapproval(device: server, userId: FakeSyncServer.userId)
        let entry = try #require(try await reapproval.list().first)
        let keys = try store.heldKeys(pin: try confirmedPin(slots), opener: .software(deviceKey))
        await #expect(throws: CredentialReapprovalError.groupNotListed) {
            try await self.approveSayingYes(reapproval, entry, keys, slots)
        }
        #expect(server.grantUploads.withLock { $0.isEmpty } && server.manifestUploads.withLock { $0.isEmpty })
        #expect(throws: (any Error).self) { try store.heldKeys(pin: try self.confirmedPin(slots), opener: .software(P256.KeyAgreement.PrivateKey())) }
    }

    private func object(_ data: Data?) throws -> [String: Any] {
        guard let data, let object = try JSONSerialization.jsonObject(with: data) as? [String: Any] else {
            throw VectorError.missing
        }
        return object
    }

    private func bytes(_ value: Any?) throws -> Data {
        guard let text = value as? String, let data = Data(base64Encoded: text) else {
            throw VectorError.missing
        }
        return data
    }

    private var nowMs: Int64 { Int64(FakeSyncServer.now.timeIntervalSince1970 * 1000) + 60_000 }

    private func moved() async throws -> (PhoneMovePrepared, FakeManifestSlots, PhoneRootKeyStore) {
        let gate = ManifestGate(store: fixture.store, device: server, now: { FakeSyncServer.now })
        let flow = PhoneMoveFlow(device: server, gate: gate, record: fixture.record)
        let prepared = try await flow.prepare(try PhoneMoveTestKit.offer(fixture, account: FakeSyncServer.userId))
        let slots = FakeManifestSlots([
            FakeSyncServer.userId: PhoneManifestSlot(base: .serverKeys(signed: prepared.oldSigned, pin: prepared.oldPin)),
        ])
        try FilePhoneManifestSlots.prepare(folder.url)
        let store = PhoneRootKeyStore(folder: folder.url, sealer: .software(deviceKey))
        try await PhoneMoveTestKit.finishSayingYes(flow, prepared, slots: slots, keyStore: store)
        return (prepared, slots, store)
    }

    private func confirmedPin(_ slots: FakeManifestSlots) throws -> PhoneManifestPin {
        try slots.update(FakeSyncServer.userId) { slot in
            guard case .confirmed(let pin) = slot.base else { throw CredentialReapprovalError.notPhoneKeys }
            return pin
        }
    }

    private func list(groups: [String]) {
        let entry: [String: Any] = [
            "id": credentialId.uuidString.lowercased(), "name": "Synthetic reader", "kind": "reader", "groups": groups,
            "publicKey": receiver.publicKey.rawRepresentation.base64EncodedString(), "pausedFor": "move",
            "pausedAt": "2026-12-07T10:00:00+00:00", "expiresAt": "2027-03-01T00:00:00.000+00:00",
        ]
        server.credentials.withLock { $0 = (try? JSONSerialization.data(withJSONObject: [entry])) ?? Data() }
    }

    // Approves; the first change 0 may ask for the date, which is answered with yes.
    private func approveSayingYes(
        _ reapproval: CredentialReapproval, _ entry: CredentialForPhone, _ keys: PhoneHeldKeys, _ slots: FakeManifestSlots
    ) async throws {
        let now = Date(timeIntervalSince1970: Double(nowMs) / 1000)
        do {
            try await reapproval.approve(entry, keys: keys, slots: slots, clock: SigningClock(now: now, server: now))
        } catch PhoneManifestSigningError.askOwner(let asked) {
            let yes = SigningClock(now: now, server: now, confirmation: asked.answered(atMs: nowMs))
            try await reapproval.approve(entry, keys: keys, slots: slots, clock: yes)
        }
    }
}
