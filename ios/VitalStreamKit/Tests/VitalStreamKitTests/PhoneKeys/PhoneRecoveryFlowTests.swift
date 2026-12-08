import CryptoKit
import Foundation
import Testing
@testable import VitalStreamKit

/// A recovery on another phone after a move: the code from the kit opens RK, RK the old keys; the change 4 follows the
/// moved manifest, names this phone, and goes with a proof of the code, never the code; it is confirmed once the server
/// names it. A wrong code, a swapped manifest or a key that does not fit stops it before anything is made.
final class PhoneRecoveryFlowTests {
    private let fixture: SyncFixture
    private let folder = SlotFolder()
    private let phoneId = UUID()

    init() throws {
        fixture = try SyncFixture()
    }

    deinit {
        folder.remove()
    }

    @Test func theCodeOpensTheOldKeys_AndTheChange4GoesWithAProofNotTheCode_ThenSettles() async throws {
        let moved = try await move()
        let server = FakeRecoveryServer(answer: try answer(moved))
        let flow = PhoneRecoveryFlow(device: server)
        let prepared = try await flow.prepare(
            code: moved.plan.keys.recoveryCode, userId: FakeSyncServer.userId, phoneId: phoneId,
            minKeyEpoch: moved.plan.manifest.keyEpoch, minCounter: moved.plan.manifest.counter, now: FakeSyncServer.now)
        #expect(prepared.kitKeyEpoch == moved.plan.manifest.keyEpoch + 1)
        let slots = FakeManifestSlots([FakeSyncServer.userId: PhoneManifestSlot(base: .confirmed(prepared.oldPin))])
        let store = PhoneRootKeyStore(folder: folder.url, sealer: .software(P256.KeyAgreement.PrivateKey()))
        try FilePhoneManifestSlots.prepare(folder.url)

        await #expect(throws: PhoneRecoveryRefusal.newCodeNotConfirmed) {
            _ = try await flow.request(prepared, typed: [1: "0000"], slots: slots, keyStore: store, clock: clock())
        }
        #expect(server.requests.withLock { $0.isEmpty })
        let due = try await requestSayingYes(flow, prepared, slots: slots, keyStore: store)
        #expect(due != nil)

        let sent = try #require(server.requests.withLock { $0.first })
        let body = try Self.object(sent)
        let manifest = try Self.bytes(body["manifest"])
        let check = try PhoneManifestVerifier.verify(manifest, against: prepared.oldPin, now: FakeSyncServer.now)
        #expect(check.manifest.change == .rotationForCause)
        #expect(check.manifest.phones.map(\.phoneId) == [phoneId])
        let code = moved.plan.keys.recoveryCode.key.withUnsafeBytes { Data($0) }
        let proof = try RecoveryVerifier.proof(
            code: code, userId: FakeSyncServer.userId, recoveryId: moved.plan.keys.recoveryId, manifest: manifest)
        #expect(body["proof"] as? String == proof.base64EncodedString())
        #expect(!String(decoding: sent, as: UTF8.self).contains(code.base64EncodedString()))

        let files = try folder.store()
        try PhoneRecoveryFlow.startSlot(prepared, in: files)
        try files.update(FakeSyncServer.userId) { $0.unconfirmed = [manifest] }
        // Until the server carries it out: no manifest for this phone, then another one (the request was overtaken).
        #expect(try await !flow.settle(FakeSyncServer.userId, phoneId: phoneId, in: files, now: FakeSyncServer.now))
        server.head.withLock { $0 = Data(SHA256.hash(data: moved.signed)) }
        #expect(try await !flow.settle(FakeSyncServer.userId, phoneId: phoneId, in: files, now: FakeSyncServer.now))
        server.head.withLock { $0 = Data(SHA256.hash(data: manifest)) }
        #expect(try await flow.settle(FakeSyncServer.userId, phoneId: phoneId, in: files, now: FakeSyncServer.now))
        #expect(try await flow.cancel(FakeSyncServer.userId, in: files))
    }

    @Test func theStageGoesFromTheKitToWaiting_BackOnCancel_AndToDoneOnceTheServerCarriesItOut() async throws {
        let moved = try await move()
        let server = FakeRecoveryServer(answer: try answer(moved))
        let flow = PhoneRecoveryFlow(device: server)
        let user = FakeSyncServer.userId
        let files = try folder.store()
        #expect(try await flow.stage(user, phoneId: phoneId, in: files, now: FakeSyncServer.now) == .enterKit)

        let prepared = try await flow.prepare(
            code: moved.plan.keys.recoveryCode, phoneId: phoneId, minKeyEpoch: moved.plan.manifest.keyEpoch,
            minCounter: moved.plan.manifest.counter, now: FakeSyncServer.now)
        try PhoneRecoveryFlow.startSlot(prepared, in: files)
        let store = PhoneRootKeyStore(folder: folder.url, sealer: .software(P256.KeyAgreement.PrivateKey()))
        _ = try await requestSayingYes(flow, prepared, slots: files, keyStore: store)
        #expect(try await flow.stage(user, phoneId: phoneId, in: files, now: FakeSyncServer.now) == .waiting)

        #expect(try await flow.cancel(user, in: files))
        #expect(server.cancels.withLock { $0 } == 1)
        #expect(try await flow.stage(user, phoneId: phoneId, in: files, now: FakeSyncServer.now) == .enterKit)

        _ = try await requestSayingYes(flow, prepared, slots: files, keyStore: store)
        let sent = try #require(server.requests.withLock { $0.last })
        let manifest = try Self.bytes(try Self.object(sent)["manifest"])
        server.head.withLock { $0 = Data(SHA256.hash(data: manifest)) }
        #expect(try await flow.stage(user, phoneId: phoneId, in: files, now: FakeSyncServer.now) == .done)
    }

    @Test func withoutTheKitsNumbers_OrWithAManifestOlderThanThem_TheRecoveryIsRefused() async throws {
        let moved = try await move()
        let flow = PhoneRecoveryFlow(device: FakeRecoveryServer(answer: try answer(moved)))
        let code = moved.plan.keys.recoveryCode
        let epoch = moved.plan.manifest.keyEpoch
        let counter = moved.plan.manifest.counter
        await #expect(throws: PhoneRecoveryRefusal.kitNumbersMissing) {
            _ = try await flow.prepare(
                code: code, userId: FakeSyncServer.userId, phoneId: phoneId, minKeyEpoch: 0, minCounter: 0, now: FakeSyncServer.now)
        }
        await #expect(throws: PhoneManifestRefusal.rollback) {
            _ = try await flow.prepare(
                code: code, userId: FakeSyncServer.userId, phoneId: phoneId, minKeyEpoch: epoch, minCounter: counter + 1,
                now: FakeSyncServer.now)
        }
        await #expect(throws: PhoneManifestRefusal.rollback) {
            _ = try await flow.prepare(
                code: code, userId: FakeSyncServer.userId, phoneId: phoneId, minKeyEpoch: epoch + 1, minCounter: counter,
                now: FakeSyncServer.now)
        }
    }

    @Test func aWrongCode_ASwappedManifest_OrAKeyThatDoesNotFit_StopBeforeAnythingIsMade() async throws {
        let moved = try await move()
        let flow = PhoneRecoveryFlow(device: FakeRecoveryServer(answer: try answer(moved)))
        await #expect(throws: PhoneRecoveryRefusal.wrongCode) {
            _ = try await flow.prepare(
                code: try RecoveryCode(bytes: Data(repeating: 1, count: RecoveryCode.size)), userId: FakeSyncServer.userId,
                phoneId: phoneId, minKeyEpoch: 1, minCounter: 1,
                now: FakeSyncServer.now)
        }
        await #expect(throws: PhoneRecoveryRefusal.notTheAccountsSeal) {
            _ = try await flow.prepare(
                code: moved.plan.keys.recoveryCode, userId: UUID(), phoneId: phoneId, minKeyEpoch: 1, minCounter: 1,
                now: FakeSyncServer.now)
        }
        var seals = moved.plan.seals
        let first = seals[0]
        seals[0] = PhoneMoveSeal(
            target: first.target, groupEpoch: first.groupEpoch, publicKey: first.publicKey, sealed: seals[1].sealed)
        let damaged = PhoneRecoveryFlow(device: FakeRecoveryServer(answer: try answer(moved, seals: seals)))
        await #expect(throws: PhoneRecoveryRefusal.keysDoNotFit) {
            _ = try await damaged.prepare(
                code: moved.plan.keys.recoveryCode, userId: FakeSyncServer.userId, phoneId: phoneId, minKeyEpoch: 1, minCounter: 1,
                now: FakeSyncServer.now)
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

    private func answer(_ moved: (signed: Data, plan: PhoneMovePlan), seals: [PhoneMoveSeal]? = nil) throws -> Data {
        let manifest = moved.plan.manifest
        let fields: [String: Any] = [
            "recoveryId": moved.plan.keys.recoveryId.uuidString, "keyEpoch": manifest.keyEpoch,
            "identityPublicKey": manifest.identityKey.base64EncodedString(),
            "sealed": moved.plan.recovery.sealed.base64EncodedString(), "manifest": moved.signed.base64EncodedString(),
            "seals": try (seals ?? moved.plan.seals).map { try JSONSerialization.jsonObject(with: try JSONEncoder().encode($0)) },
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

    private func clock(_ confirmation: OwnerTimeConfirmation? = nil) -> SigningClock {
        SigningClock(now: FakeSyncServer.now, server: FakeSyncServer.now, confirmation: confirmation)
    }

    private func requestSayingYes(
        _ flow: PhoneRecoveryFlow, _ prepared: PhoneRecoveryPrepared, slots: any PhoneManifestSlots, keyStore: PhoneRootKeyStore
    ) async throws -> Date? {
        let groups = prepared.recoveryCode.split(separator: "-").map(String.init)
        let typed = Dictionary(uniqueKeysWithValues: prepared.groupsToTypeBack.map { ($0, groups[$0 - 1]) })
        do {
            return try await flow.request(prepared, typed: typed, slots: slots, keyStore: keyStore, clock: clock())
        } catch PhoneManifestSigningError.askOwner(let asked) {
            let yes = asked.answered(atMs: Int64(FakeSyncServer.now.timeIntervalSince1970 * 1000))
            return try await flow.request(prepared, typed: typed, slots: slots, keyStore: keyStore, clock: clock(yes))
        }
    }
}
