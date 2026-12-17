import CryptoKit
import Foundation
import Testing
@testable import VitalStreamKit

/// A new kit on the phone after a move: every key of the epoch opens, the change 4 follows the phone's pin and keeps the
/// phone, the new RK is stored only once the server took it, and the intake's final refusal keeps the old keys and sets the change aside, and any other answer keeps the new kit waiting.
final class PhoneKitRenewalTests {
    private let fixture: SyncFixture
    private let folder = SlotFolder()
    private let deviceKey = P256.KeyAgreement.PrivateKey()

    init() throws {
        fixture = try SyncFixture()
    }

    deinit {
        folder.remove()
    }

    @Test func theNewKitReplacesTheKeys_OnlyOnceTheServerTookIt() async throws {
        // After one earlier kit, so that the phone's keys hold history keys beside the listed ones.
        let (slots, store, pin, oldRoot) = try await renewedOnce()
        let server = FakeKitServer()
        let renewal = PhoneKitRenewal(device: server, userId: FakeSyncServer.userId)
        let keys = try store.allKeys(pin: pin, opener: .software(deviceKey))
        #expect(keys.groups.count > pin.listed.count)
        let prepared = try PhoneKitRenewal.prepared(pin, keys)
        #expect(prepared.kitKeyEpoch == pin.keyEpoch + 1 && prepared.kitCounter == pin.counter + 1)

        // Refused (409): set aside at once. Busy (503): the head decides, and it names the old manifest: set aside too.
        server.reply.withLock { $0 = .refused }
        await #expect(throws: PhoneRecoveryRefusal.refused) { try await self.finishSayingYes(renewal, prepared, slots, store) }
        try expectOldKeys(slots, store, oldRoot)
        server.reply.withLock { $0 = .busy }
        await #expect(throws: APIError.self) { try await self.finishSayingYes(renewal, prepared, slots, store) }
        try expectOldKeys(slots, store, oldRoot)

        server.reply.withLock { $0 = .taken }
        try await finishSayingYes(renewal, prepared, slots, store)
        let manifest = try #require(server.renewals.withLock { $0.first })
        let check = try PhoneManifestVerifier.verify(manifest, against: pin, now: FakeSyncServer.now)
        #expect(check.manifest.change == .rotationForCause)
        #expect(check.manifest.phones.map(\.phoneId) == [pin.phone.phoneId])
        try expectNewKeys(slots, store, prepared, pin)
    }

    // Not the intake's final answer: nothing is set aside while the head cannot say, and the old keys keep working.
    @Test(arguments: [FakeRefusal.intake("a_new_reason"), .intake("RecoveryChanged"), .status(409), .status(400), .status(403), .status(422), .status(429)])
    func aRefusalThatIsNotFinal_KeepsTheNewKitWaiting(_ refusal: FakeRefusal) async throws {
        let (slots, store, pin, oldRoot) = try await moved()
        let server = FakeKitServer()
        server.reply.withLock { $0 = .rejected(refusal) }
        server.headReachable.withLock { $0 = false }
        let renewal = PhoneKitRenewal(device: server, userId: FakeSyncServer.userId)
        let prepared = try PhoneKitRenewal.prepared(pin, try store.allKeys(pin: pin, opener: .software(deviceKey)))
        await #expect(throws: (any Error).self) { try await self.finishSayingYes(renewal, prepared, slots, store) }
        #expect(try PhoneKeyChangeSettlement.waitingChange(FakeSyncServer.userId, slots) != nil)
        #expect(try store.rootKey(userId: FakeSyncServer.userId, opener: .software(deviceKey)) == oldRoot)

        // The server takes it on the next try: the pending keys become the phone's.
        server.reply.withLock { $0 = .taken }
        try await finishSayingYes(renewal, prepared, slots, store)
        try expectNewKeys(slots, store, prepared, pin)
    }

    // The kit endpoint's own final reasons are refusals even though the intake's list does not know them; the head is
    // reachable and names the old manifest, as it does for a refusal that stored nothing.
    @Test(arguments: ["recovery_waiting", "code", "seals", "kit_pending", "Frozen"])
    func theKitEndpointsOwnFinalReason_IsARefusal_AndSetsTheChangeAside(_ reason: String) async throws {
        let (slots, store, pin, oldRoot) = try await moved()
        let server = FakeKitServer()
        server.reply.withLock { $0 = .rejected(.intake(reason)) }
        server.head.withLock { $0 = pin.manifestHash }
        let renewal = PhoneKitRenewal(device: server, userId: FakeSyncServer.userId)
        let prepared = try PhoneKitRenewal.prepared(pin, try store.allKeys(pin: pin, opener: .software(deviceKey)))
        await #expect(throws: PhoneRecoveryRefusal.refused) { try await self.finishSayingYes(renewal, prepared, slots, store) }
        try expectOldKeys(slots, store, oldRoot)
    }

    // A live 409 without the intake's reason arrives as `conflict`: it is not the intake's judgement, so the change waits
    // for the head (here unreachable) instead of being set aside.
    @Test func aLiveConflict_WaitsForTheHead_NotSetAside() async throws {
        let (slots, store, pin, _) = try await moved()
        let server = FakeKitServer()
        server.reply.withLock { $0 = .rejected(.status(409)) }
        let renewal = PhoneKitRenewal(device: server, userId: FakeSyncServer.userId)
        let prepared = try PhoneKitRenewal.prepared(pin, try store.allKeys(pin: pin, opener: .software(deviceKey)))
        server.headReachable.withLock { $0 = false }
        await #expect(throws: (any Error).self) { try await self.finishSayingYes(renewal, prepared, slots, store) }
        #expect(try PhoneKeyChangeSettlement.waitingChange(FakeSyncServer.userId, slots) != nil)
    }

    @Test func aLostReply_IsDecidedByTheHead_AlsoAfterARestart() async throws {
        let (slots, store, pin, oldRoot) = try await moved()
        let server = FakeKitServer()
        let renewal = PhoneKitRenewal(device: server, userId: FakeSyncServer.userId)
        let prepared = try PhoneKitRenewal.prepared(pin, try store.allKeys(pin: pin, opener: .software(deviceKey)))

        // Lost before the server, and the head names the old manifest: set aside.
        server.reply.withLock { $0 = .lostBefore }
        server.head.withLock { $0 = pin.manifestHash }
        await #expect(throws: URLError.self) { try await self.finishSayingYes(renewal, prepared, slots, store) }
        try expectOldKeys(slots, store, oldRoot)

        // Taken with the answer lost, and no head either (offline): the change waits beside the old keys, which still work.
        server.reply.withLock { $0 = .lostAfter }
        server.headReachable.withLock { $0 = false }
        await #expect(throws: URLError.self) { try await self.finishSayingYes(renewal, prepared, slots, store) }
        #expect(try PhoneKeyChangeSettlement.waitingChange(FakeSyncServer.userId, slots) != nil)
        #expect(try store.rootKey(userId: FakeSyncServer.userId, opener: .software(deviceKey)) == oldRoot)

        // After a restart the head names the change: the pending keys become the phone's.
        server.headReachable.withLock { $0 = true }
        let restarted = PhoneRootKeyStore(folder: folder.url, sealer: .software(deviceKey))
        let outcome = try await PhoneKeyChangeSettlement.settle(
            userId: FakeSyncServer.userId, slots: slots, keyStore: restarted, device: server, now: FakeSyncServer.now)
        #expect(outcome == .taken)
        try expectNewKeys(slots, restarted, prepared, pin)
    }

    @Test func aServerErrorAfterTheCommit_KeepsThePendingKeys_AndTheHeadPromotesThem() async throws {
        let (slots, store, pin, _) = try await moved()
        let server = FakeKitServer()
        server.reply.withLock { $0 = .takenThenFails }
        let renewal = PhoneKitRenewal(device: server, userId: FakeSyncServer.userId)
        let prepared = try PhoneKitRenewal.prepared(pin, try store.allKeys(pin: pin, opener: .software(deviceKey)))
        try await finishSayingYes(renewal, prepared, slots, store)
        try expectNewKeys(slots, store, prepared, pin)
    }

    @Test func aServerErrorWithoutAHead_LeavesTheChangeWaitingBesideWorkingKeys() async throws {
        let (slots, store, pin, oldRoot) = try await moved()
        let server = FakeKitServer()
        server.reply.withLock { $0 = .takenThenFails }
        server.headReachable.withLock { $0 = false }
        let renewal = PhoneKitRenewal(device: server, userId: FakeSyncServer.userId)
        let prepared = try PhoneKitRenewal.prepared(pin, try store.allKeys(pin: pin, opener: .software(deviceKey)))
        await #expect(throws: URLError.self) { try await self.finishSayingYes(renewal, prepared, slots, store) }
        #expect(try PhoneKeyChangeSettlement.waitingChange(FakeSyncServer.userId, slots) != nil)
        #expect(try store.rootKey(userId: FakeSyncServer.userId, opener: .software(deviceKey)) == oldRoot)
    }

    @Test func aNewKitWithoutTheCodeWaits_KeepingTheOldKeys_UntilCancelled() async throws {
        let (slots, store, pin, oldRoot) = try await moved()
        let server = FakeKitServer()
        server.reply.withLock { $0 = .held }
        let renewal = PhoneKitRenewal(device: server, userId: FakeSyncServer.userId)
        let prepared = try PhoneKitRenewal.prepared(pin, try store.allKeys(pin: pin, opener: .software(deviceKey)))
        let groups = prepared.recoveryCode.split(separator: "-").map(String.init)
        let typed = Dictionary(uniqueKeysWithValues: prepared.groupsToTypeBack.map { ($0, groups[$0 - 1]) })
        let clock = SigningClock(now: FakeSyncServer.now, server: FakeSyncServer.now)
        var outcome: PhoneKitRenewalOutcome
        do {
            outcome = try await renewal.finish(prepared, typed: typed, slots: slots, keyStore: store, clock: clock)
        } catch PhoneManifestSigningError.askOwner(let asked) {
            let yes = SigningClock(
                now: FakeSyncServer.now, server: FakeSyncServer.now,
                confirmation: asked.answered(atMs: Int64(FakeSyncServer.now.timeIntervalSince1970 * 1000)))
            outcome = try await renewal.finish(prepared, typed: typed, slots: slots, keyStore: store, clock: yes)
        }
        guard case .waiting = outcome else {
            Issue.record("not waiting: \(outcome)")
            return
        }
        #expect(try PhoneKeyChangeSettlement.waitingChange(FakeSyncServer.userId, slots) != nil)
        #expect(try store.rootKey(userId: FakeSyncServer.userId, opener: .software(deviceKey)) == oldRoot)
        let settled = try await PhoneKeyChangeSettlement.settle(
            userId: FakeSyncServer.userId, slots: slots, keyStore: store, device: server, now: FakeSyncServer.now)
        #expect(settled == .waiting)

        #expect(try await renewal.cancelPending(slots: slots, keyStore: store))
        try expectOldKeys(slots, store, oldRoot)
    }

    @Test func thePinnedPhoneCancelsAWaitingRecovery() async throws {
        let server = FakeKitServer()
        #expect(try await PhoneKitRenewal(device: server, userId: FakeSyncServer.userId).cancelWaitingRecovery())
        #expect(server.cancels.withLock { $0 } == 1)
    }

    private func expectOldKeys(_ slots: FakeManifestSlots, _ store: PhoneRootKeyStore, _ oldRoot: SymmetricKey) throws {
        #expect(try slots.update(FakeSyncServer.userId) { $0.unconfirmed }.isEmpty)
        #expect(try store.rootKey(userId: FakeSyncServer.userId, opener: .software(deviceKey)) == oldRoot)
        #expect(try !store.promotePending(userId: FakeSyncServer.userId))
    }

    private func expectNewKeys(
        _ slots: FakeManifestSlots, _ store: PhoneRootKeyStore, _ prepared: PhoneKitRenewalPrepared, _ pin: PhoneManifestPin
    ) throws {
        #expect(try store.rootKey(userId: FakeSyncServer.userId, opener: .software(deviceKey)) == prepared.plan.keys.rootKey)
        let confirmed = try slots.update(FakeSyncServer.userId) { slot -> PhoneManifestPin? in
            guard case .confirmed(let now) = slot.base, slot.unconfirmed.isEmpty else { return nil }
            return now
        }
        #expect(confirmed?.keyEpoch == pin.keyEpoch + 1)
    }

    private func moved() async throws -> (FakeManifestSlots, PhoneRootKeyStore, PhoneManifestPin, SymmetricKey) {
        let genesis = try await GenesisKit.make(
            server: FakeMoveServer(fixture.server), phoneId: fixture.record.deviceId, folder: folder, deviceKey: deviceKey)
        let pin = try genesis.slots.update(FakeSyncServer.userId) { slot -> PhoneManifestPin in
            guard case .confirmed(let pin) = slot.base else { throw PhoneManifestSigningError.noSlot }
            return pin
        }
        return (genesis.slots, genesis.store, pin, genesis.plan.keys.rootKey)
    }

    private func renewedOnce() async throws -> (FakeManifestSlots, PhoneRootKeyStore, PhoneManifestPin, SymmetricKey) {
        let (slots, store, pin, _) = try await moved()
        let server = FakeKitServer()
        server.reply.withLock { $0 = .taken }
        let prepared = try PhoneKitRenewal.prepared(pin, try store.allKeys(pin: pin, opener: .software(deviceKey)))
        try await finishSayingYes(PhoneKitRenewal(device: server, userId: FakeSyncServer.userId), prepared, slots, store)
        let renewed = try slots.update(FakeSyncServer.userId) { slot -> PhoneManifestPin in
            guard case .confirmed(let pin) = slot.base else { throw PhoneManifestSigningError.noSlot }
            return pin
        }
        return (slots, store, renewed, prepared.plan.keys.rootKey)
    }

    private func finishSayingYes(
        _ renewal: PhoneKitRenewal, _ prepared: PhoneKitRenewalPrepared, _ slots: FakeManifestSlots, _ store: PhoneRootKeyStore
    ) async throws {
        let groups = prepared.recoveryCode.split(separator: "-").map(String.init)
        let typed = Dictionary(uniqueKeysWithValues: prepared.groupsToTypeBack.map { ($0, groups[$0 - 1]) })
        let clock = SigningClock(now: FakeSyncServer.now, server: FakeSyncServer.now)
        do {
            _ = try await renewal.finish(prepared, typed: typed, slots: slots, keyStore: store, clock: clock)
        } catch PhoneManifestSigningError.askOwner(let asked) {
            let yes = SigningClock(
                now: FakeSyncServer.now, server: FakeSyncServer.now,
                confirmation: asked.answered(atMs: Int64(FakeSyncServer.now.timeIntervalSince1970 * 1000)))
            _ = try await renewal.finish(prepared, typed: typed, slots: slots, keyStore: store, clock: yes)
        }
    }
}
