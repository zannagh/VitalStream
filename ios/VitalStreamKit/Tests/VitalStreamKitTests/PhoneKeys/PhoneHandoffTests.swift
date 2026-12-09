import CryptoKit
import Foundation
import Testing
@testable import VitalStreamKit

/// A move between phones after a real move: the new phone's QR code reads back strictly; the old phone hands over its upload
/// key sealed to that code and signed; the new phone opens the old keys with the recovery code, checks the handed key is
/// the pinned phone's, and sends a co-signed change 3 naming itself with the QR code's key and the phone-change proof; the
/// old phone then archives its slot.
final class PhoneHandoffTests {
    private let fixture: SyncFixture
    private let folder = SlotFolder()
    private let newDevice = UUID()

    init() throws {
        fixture = try SyncFixture()
    }

    deinit {
        folder.remove()
    }

    @Test func theQRCodeReadsBackStrictly() throws {
        let session = PhoneHandoffSession(server: "https://health.example.org", accountId: UUID(), deviceId: newDevice)
        #expect(try PhoneHandoffOffer(parsing: session.offer.text) == session.offer)
        #expect(session.offer.words.count == 8)
        #expect(throws: BrowserReaderOfferError.malformed) {
            _ = try PhoneHandoffOffer(parsing: session.offer.text.replacingOccurrences(of: "vs-phone-handoff", with: "vs-phone-move"))
        }
    }

    @Test func theOldPhoneHandsOver_TheNewPhoneTakesOverWithTheKit_AndTheOldSlotIsArchived() async throws {
        let moved = try await move()
        let user = FakeSyncServer.userId
        let server = FakeHandoffServer(answer: try answer(moved))
        let session = PhoneHandoffSession(server: fixture.record.server.origin, accountId: user, deviceId: newDevice)
        let handoffId = try await PhoneHandoffSender(device: server, userId: user).send(
            session.offer, upload: moved.plan.keys.upload, now: FakeSyncServer.now)
        let takeover = PhoneHandoffTakeover(device: server, session: session)
        #expect(try await takeover.isHandedOver())

        let prepared = try await takeover.prepare(
            code: moved.plan.keys.recoveryCode, minKeyEpoch: moved.plan.manifest.keyEpoch, minCounter: moved.plan.manifest.counter,
            now: FakeSyncServer.now)
        let slots = FakeManifestSlots([user: PhoneManifestSlot(base: .confirmed(prepared.oldPin))])
        try FilePhoneManifestSlots.prepare(folder.url)
        let store = PhoneRootKeyStore(folder: folder.url, sealer: .software(P256.KeyAgreement.PrivateKey()))
        try await finishSayingYes(takeover, prepared, slots, store)

        let body = try Self.object(try #require(server.changes.withLock { $0.first }))
        let manifest = try Self.bytes(body["manifest"])
        let check = try PhoneManifestVerifier.verify(manifest, against: prepared.oldPin, now: FakeSyncServer.now)
        #expect(check.outcome == .needsConfirmation)
        #expect(check.manifest.change == .rotation)
        #expect(check.manifest.phones.map(\.phoneId) == [newDevice])
        #expect(check.manifest.phones.first?.uploadKey == session.offer.uploadKey)
        let code = moved.plan.keys.recoveryCode.key.withUnsafeBytes { Data($0) }
        let proof = try RecoveryVerifier.phoneChangeProof(
            code: code, userId: user, recoveryId: moved.plan.keys.recoveryId, handoffId: handoffId, manifest: manifest)
        #expect(try Self.bytes(body["proof"]) == proof)
        #expect(!String(decoding: try #require(server.changes.withLock { $0.first }), as: UTF8.self).contains(code.base64EncodedString()))

        // The old phone, which handed over (the marker), learns it was unpaired: its slot is archived and its keys deleted.
        let files = try folder.store()
        try files.create(user, base: .confirmed(prepared.oldPin))
        let oldKeys = PhoneRootKeyStore(folder: folder.url, sealer: .software(P256.KeyAgreement.PrivateKey()))
        try oldKeys.store(moved.plan)
        try PhoneKeyRetirement.markHandedOver(user, folder: folder.url)
        #expect(try await PhoneHandoffSender(device: server, userId: user).settle(slots: files, keyStore: oldKeys, folder: folder.url))
        #expect(!FileManager.default.fileExists(atPath: files.file(user).path))
        #expect(throws: (any Error).self) { try oldKeys.rootKey(userId: user, opener: .software(P256.KeyAgreement.PrivateKey())) }
        #expect(!FileManager.default.fileExists(atPath: folder.url.appendingPathComponent("\(user.uuidString.lowercased()).keys").path))
    }

    @Test func theOldPhoneKeepsItsSlotUntilTheServerSaysUnpaired_ANotFoundIsNotEnough() async throws {
        let moved = try await move()
        let user = FakeSyncServer.userId
        let server = FakeHandoffServer(answer: try answer(moved))
        try FilePhoneManifestSlots.prepare(folder.url)
        let files = try folder.store()
        let pin = try PhoneManifestVerifier.verifyFirstUse(
            moved.signed,
            PhoneManifestFirstUse(
                userId: user, identityFingerprint: try Fingerprint.of(moved.plan.manifest.identityKey, role: .phoneIdentity),
                minKeyEpoch: 1, minCounter: 1),
            now: FakeSyncServer.now).pin
        try files.create(user, base: .confirmed(try #require(pin)))
        let keys = PhoneRootKeyStore(folder: folder.url, sealer: .software(P256.KeyAgreement.PrivateKey()))
        let sender = PhoneHandoffSender(device: server, userId: user)
        #expect(try await !sender.settle(slots: files, keyStore: keys, folder: folder.url))
        server.headMissing.withLock { $0 = true }
        #expect(try await !sender.settle(slots: files, keyStore: keys, folder: folder.url))
        #expect(FileManager.default.fileExists(atPath: files.file(user).path))
    }

    @Test func theSenderRefusesAnotherAccountsCode() async throws {
        let server = FakeHandoffServer(answer: Data())
        let session = PhoneHandoffSession(server: fixture.record.server.origin, accountId: UUID(), deviceId: newDevice)
        await #expect(throws: BrowserReaderOfferError.otherAccount) {
            _ = try await PhoneHandoffSender(device: server, userId: FakeSyncServer.userId).send(
                session.offer, upload: Curve25519.Signing.PrivateKey(), now: FakeSyncServer.now)
        }
        #expect(server.handoff.withLock { $0 } == nil)
    }

    @Test func withoutAHandoff_WithASwappedHandoffId_OrAWrongNewCode_NothingIsSent_AndARefusalIsReported() async throws {
        let moved = try await move()
        let user = FakeSyncServer.userId
        let server = FakeHandoffServer(answer: try answer(moved))
        let session = PhoneHandoffSession(server: fixture.record.server.origin, accountId: user, deviceId: newDevice)
        let takeover = PhoneHandoffTakeover(device: server, session: session)
        let (epoch, counter) = (moved.plan.manifest.keyEpoch, moved.plan.manifest.counter)
        await #expect(throws: PhoneRecoveryRefusal.notHandedOver) {
            _ = try await takeover.prepare(code: moved.plan.keys.recoveryCode, minKeyEpoch: epoch, minCounter: counter, now: FakeSyncServer.now)
        }
        _ = try await PhoneHandoffSender(device: server, userId: user).send(session.offer, upload: moved.plan.keys.upload, now: FakeSyncServer.now)

        // The seal names the handoff: a server naming another one gets nothing opened.
        server.swappedHandoffId.withLock { $0 = UUID() }
        await #expect(throws: (any Error).self) {
            _ = try await takeover.prepare(code: moved.plan.keys.recoveryCode, minKeyEpoch: epoch, minCounter: counter, now: FakeSyncServer.now)
        }
        server.swappedHandoffId.withLock { $0 = nil }

        let prepared = try await takeover.prepare(
            code: moved.plan.keys.recoveryCode, minKeyEpoch: epoch, minCounter: counter, now: FakeSyncServer.now)
        let slots = FakeManifestSlots([user: PhoneManifestSlot(base: .confirmed(prepared.oldPin))])
        try FilePhoneManifestSlots.prepare(folder.url)
        let store = PhoneRootKeyStore(folder: folder.url, sealer: .software(P256.KeyAgreement.PrivateKey()))
        let clock = SigningClock(now: FakeSyncServer.now, server: FakeSyncServer.now)
        await #expect(throws: PhoneRecoveryRefusal.newCodeNotConfirmed) {
            try await takeover.finish(prepared, typed: [1: "0000"], slots: slots, keyStore: store, clock: clock)
        }
        server.refuseChange.withLock { $0 = true }
        await #expect(throws: PhoneRecoveryRefusal.refused) {
            try await self.finishSayingYes(takeover, prepared, slots, store)
        }
        #expect(server.changes.withLock { $0.isEmpty })
    }

    @Test func aHandedKeyThatIsNotThePinnedPhonesIsRefused() async throws {
        let moved = try await move()
        let server = FakeHandoffServer(answer: try answer(moved))
        let session = PhoneHandoffSession(server: fixture.record.server.origin, accountId: FakeSyncServer.userId, deviceId: newDevice)
        _ = try await PhoneHandoffSender(device: server, userId: FakeSyncServer.userId).send(
            session.offer, upload: Curve25519.Signing.PrivateKey(), now: FakeSyncServer.now)
        await #expect(throws: PhoneRecoveryRefusal.keysDoNotFit) {
            _ = try await PhoneHandoffTakeover(device: server, session: session).prepare(
                code: moved.plan.keys.recoveryCode, minKeyEpoch: moved.plan.manifest.keyEpoch,
                minCounter: moved.plan.manifest.counter, now: FakeSyncServer.now)
        }
    }

    private func finishSayingYes(
        _ takeover: PhoneHandoffTakeover, _ prepared: PhoneHandoffPrepared, _ slots: FakeManifestSlots, _ store: PhoneRootKeyStore
    ) async throws {
        let groups = prepared.recoveryCode.split(separator: "-").map(String.init)
        let typed = Dictionary(uniqueKeysWithValues: prepared.groupsToTypeBack.map { ($0, groups[$0 - 1]) })
        let clock = SigningClock(now: FakeSyncServer.now, server: FakeSyncServer.now)
        do {
            try await takeover.finish(prepared, typed: typed, slots: slots, keyStore: store, clock: clock)
        } catch PhoneManifestSigningError.askOwner(let asked) {
            let yes = SigningClock(
                now: FakeSyncServer.now, server: FakeSyncServer.now,
                confirmation: asked.answered(atMs: Int64(FakeSyncServer.now.timeIntervalSince1970 * 1000)))
            try await takeover.finish(prepared, typed: typed, slots: slots, keyStore: store, clock: yes)
        }
    }

    private func move() async throws -> (signed: Data, plan: PhoneMovePlan) {
        let server = FakeMoveServer(fixture.server)
        let gate = ManifestGate(store: fixture.store, device: server, now: { FakeSyncServer.now })
        let flow = PhoneMoveFlow(device: server, gate: gate, record: fixture.record)
        let prepared = try await flow.prepare(try PhoneMoveTestKit.offer(fixture, account: FakeSyncServer.userId))
        let slots = FakeManifestSlots([
            FakeSyncServer.userId: PhoneManifestSlot(base: .serverKeys(signed: prepared.oldSigned, pin: prepared.oldPin)),
        ])
        try FilePhoneManifestSlots.prepare(folder.url)
        let store = PhoneRootKeyStore(folder: folder.url, sealer: .software(P256.KeyAgreement.PrivateKey()))
        try await PhoneMoveTestKit.finishSayingYes(flow, prepared, slots: slots, keyStore: store)
        let sent = try #require(server.completions.withLock { $0.first })
        return (try Self.bytes(try Self.object(sent)["manifest"]), prepared.plan)
    }

    private func answer(_ moved: (signed: Data, plan: PhoneMovePlan)) throws -> Data {
        let manifest = moved.plan.manifest
        let fields: [String: Any] = [
            "recoveryId": moved.plan.keys.recoveryId.uuidString, "keyEpoch": manifest.keyEpoch,
            "identityPublicKey": manifest.identityKey.base64EncodedString(),
            "sealed": moved.plan.recovery.sealed.base64EncodedString(), "manifest": moved.signed.base64EncodedString(),
            "seals": try moved.plan.seals.map { try JSONSerialization.jsonObject(with: try JSONEncoder().encode($0)) },
        ]
        return try JSONSerialization.data(withJSONObject: fields)
    }

    private static func object(_ data: Data) throws -> [String: Any] {
        guard let object = try JSONSerialization.jsonObject(with: data) as? [String: Any] else {
            throw VS1Error.malformedEncoding
        }
        return object
    }

    private static func bytes(_ value: Any?) throws -> Data {
        guard let text = value as? String, let data = Data(base64Encoded: text) else {
            throw VS1Error.malformedEncoding
        }
        return data
    }
}
