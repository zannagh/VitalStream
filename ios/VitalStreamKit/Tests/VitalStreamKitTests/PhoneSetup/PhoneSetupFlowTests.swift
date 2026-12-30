import CryptoKit
import Foundation
import Testing
@testable import VitalStreamKit

/// The setup after the enrolment, against a server that has no manifest for the account: its signed "no manifest", the
/// owner's recovery groups, the genesis sent once with its seals, a lost reply settled, and RK stored for this phone only.
final class PhoneSetupFlowTests {
    private let server = FakeSetupServer()
    private let folder = SlotFolder()
    private let deviceKey = P256.KeyAgreement.PrivateKey()

    deinit {
        folder.remove()
    }

    @Test func theSetupSendsTheGenesis_AfterTheOwnerTypedTheGroups() async throws {
        let flow = try flow()
        let prepared = try await flow.prepare()
        #expect(prepared.kitKeyEpoch == 1 && prepared.kitCounter == 1)
        #expect(prepared.identityWords.count == 8)
        let (slots, keyStore) = try started(prepared)

        await #expect(throws: PhoneMoveRefusal.recoveryNotConfirmed) {
            try await flow.finish(prepared, typed: [1: "0000"], slots: slots, keyStore: keyStore, clock: self.clock())
        }
        #expect(server.completions.withLock { $0.isEmpty })

        try await finishSayingYes(flow, prepared, slots, keyStore)
        #expect(server.completions.withLock { $0.count } == 1)
        let first = try #require(server.completions.withLock { $0.first })
        let body = try #require(try JSONSerialization.jsonObject(with: first) as? [String: Any])
        #expect(Set(body.keys) == ["manifest", "seals", "recovery"])
        #expect((body["seals"] as? [Any])?.count == prepared.plan.seals.count)
        let recovery = try #require(body["recovery"] as? [String: Any])
        #expect(Set(recovery.keys) == ["recoveryId", "sealed", "verifier"])

        guard case .confirmed(let pin) = try slots.update(server.userId, { $0.base }) else {
            Issue.record("the genesis was not confirmed")
            return
        }
        #expect(pin.phone.phoneId == server.deviceId)
        #expect(try keyStore.rootKey(userId: server.userId, opener: .software(deviceKey)) == prepared.plan.keys.rootKey)
    }

    @Test func aLostReplyIsSettledByTheServersManifest_AndAFailedSendSignsTheSameBytesAgain() async throws {
        let flow = try flow()
        let prepared = try await flow.prepare()
        let (slots, keyStore) = try started(prepared)

        server.reply.withLock { $0 = .failed }
        await #expect(throws: URLError.self) { try await self.finishSayingYes(flow, prepared, slots, keyStore) }
        server.reply.withLock { $0 = .lost }
        try await finishSayingYes(flow, prepared, slots, keyStore)
        let sent = server.completions.withLock { $0 }
        #expect(sent.count == 2)
        #expect(try manifest(sent[0]) == manifest(sent[1]))
        #expect(try await flow.settle(server.userId, in: slots))
        guard case .confirmed = try slots.update(server.userId, { $0.base }) else {
            Issue.record("the genesis was not confirmed")
            return
        }
    }

    @Test func afterARestartAStoredGenesisIsConfirmed_AndAnUnsentOneIsNot() async throws {
        let flow = try flow()
        let prepared = try await flow.prepare()
        let (slots, keyStore) = try started(prepared)
        server.reply.withLock { $0 = .failed }
        await #expect(throws: URLError.self) { try await self.finishSayingYes(flow, prepared, slots, keyStore) }
        #expect(try await !flow.settle(server.userId, in: slots))

        // A later attempt with new keys starts the slot again: the server never took the first genesis.
        let again = try await flow.prepare()
        try PhoneSetupFlow.startSlot(again, in: slots)
        #expect(try slots.update(server.userId, { $0.unconfirmed }).isEmpty)
        server.reply.withLock { $0 = .lost }
        try await finishSayingYes(flow, again, slots, keyStore)
        let sent = server.completions.withLock { $0 }
        #expect(try manifest(sent[0]) != manifest(sent[sent.count - 1]))
        #expect(try await flow.settle(server.userId, in: slots))
    }

    @Test func aServerThatHoldsAManifestOrAnotherKeyProvesNoNewAccount() async throws {
        server.stored.withLock { $0 = Data([1, 2, 3]) }
        await #expect(throws: PhoneManifestSigningError.newAccountUnproven) { _ = try await self.flow().prepare() }

        server.stored.withLock { $0 = nil }
        let other = try server.record
        let pinnedElsewhere = PairingRecord(
            server: other.server, deviceId: other.deviceId, identityKeyFingerprint: Data(),
            queueSigningKeyFingerprint: Data(repeating: 1, count: 32), pairedAt: other.pairedAt, accountId: other.accountId)
        await #expect(throws: PhoneManifestSigningError.newAccountUnproven) {
            _ = try await PhoneSetupFlow(device: self.server, record: pinnedElsewhere, now: { FakeSetupServer.now }).prepare()
        }
        #expect(server.completions.withLock { $0.isEmpty })
    }

    @Test func afterAResetTheOldSlotIsSetAsideWithTheOwnersYes_AndANewGenesisIsSent() async throws {
        let flow = try flow()
        let first = try await flow.prepare()
        let (slots, keyStore) = try started(first)
        try await finishSayingYes(flow, first, slots, keyStore)
        #expect(try !PhoneSetupFlow.isFromBefore(UUID(), in: slots))

        // The account is reset: the server holds no manifest, and the confirmed slot no longer counts as a finished setup.
        server.stored.withLock { $0 = nil }
        #expect(try await !flow.settle(server.userId, in: slots))
        #expect(try PhoneSetupFlow.isFromBefore(server.userId, in: slots))
        let again = try await flow.prepare()
        #expect(throws: PhoneManifestSigningError.slotExists) { try PhoneSetupFlow.startSlot(again, in: slots) }
        let nowMs = Int64(FakeSetupServer.now.timeIntervalSince1970 * 1000)
        let stale = OwnerResetConfirmation(testingOnly: server.userId, confirmedAtMs: nowMs - 700_000)
        #expect(throws: PhoneManifestSigningError.resetUnconfirmed) {
            try slots.startAgainAfterReset(again.proof, confirmed: stale, nowMs: nowMs)
        }

        try slots.startAgainAfterReset(
            again.proof, confirmed: OwnerResetConfirmation(testingOnly: server.userId, confirmedAtMs: nowMs), nowMs: nowMs)
        #expect(try !PhoneSetupFlow.isFromBefore(server.userId, in: slots))
        try PhoneSetupFlow.startSlot(again, in: slots)
        try await finishSayingYes(flow, again, slots, keyStore)

        let sent = server.completions.withLock { $0 }
        #expect(sent.count == 2)
        #expect(try manifest(sent[0]) != manifest(sent[1]))
        #expect(try await flow.settle(server.userId, in: slots))
        #expect(try keyStore.rootKey(userId: server.userId, opener: .software(deviceKey)) == again.plan.keys.rootKey)
        let archived = try FileManager.default.contentsOfDirectory(atPath: folder.url.path).filter { $0.hasSuffix(".archived") }
        // The old slot, and the old keys beside it.
        #expect(archived.filter { $0.contains(".slot.") }.count == 1)
        #expect(archived.filter { $0.contains(".keys.") }.count == 1 && archived.count == 2)
    }

    @Test func afterAResetAServerThatClaimsAManifestSetsNothingAside() async throws {
        let flow = try flow()
        let first = try await flow.prepare()
        let (slots, keyStore) = try started(first)
        try await finishSayingYes(flow, first, slots, keyStore)

        // No server manifest is ever taken as a reason to start again: only the signed "no manifest" is.
        server.stored.withLock { $0 = Data([1, 2, 3]) }
        await #expect(throws: PhoneManifestSigningError.newAccountUnproven) { _ = try await flow.prepare() }
        guard case .confirmed = try slots.update(server.userId, { $0.base }) else {
            Issue.record("the old slot was touched")
            return
        }
        #expect(server.completions.withLock { $0.count } == 1)
    }

    private func flow() throws -> PhoneSetupFlow {
        PhoneSetupFlow(device: server, record: try server.record, now: { FakeSetupServer.now })
    }

    private func started(_ prepared: PhoneSetupPrepared) throws -> (FilePhoneManifestSlots, PhoneRootKeyStore) {
        let slots = try folder.store()
        try PhoneSetupFlow.startSlot(prepared, in: slots)
        return (slots, PhoneRootKeyStore(folder: folder.url, sealer: .software(deviceKey)))
    }

    private func clock(_ confirmation: OwnerTimeConfirmation? = nil) -> SigningClock {
        SigningClock(now: FakeSetupServer.now, server: FakeSetupServer.now, confirmation: confirmation)
    }

    private func manifest(_ body: Data) throws -> String? {
        (try JSONSerialization.jsonObject(with: body) as? [String: Any])?["manifest"] as? String
    }

    private func finishSayingYes(
        _ flow: PhoneSetupFlow, _ prepared: PhoneSetupPrepared, _ slots: FilePhoneManifestSlots, _ keyStore: PhoneRootKeyStore
    ) async throws {
        let groups = prepared.recoveryCode.split(separator: "-").map(String.init)
        let typed = Dictionary(uniqueKeysWithValues: prepared.groupsToTypeBack.map { ($0, groups[$0 - 1]) })
        do {
            try await flow.finish(prepared, typed: typed, slots: slots, keyStore: keyStore, clock: clock())
        } catch PhoneManifestSigningError.askOwner(let asked) {
            let yes = asked.answered(atMs: Int64(FakeSetupServer.now.timeIntervalSince1970 * 1000))
            try await flow.finish(prepared, typed: typed, slots: slots, keyStore: keyStore, clock: clock(yes))
        }
    }
}
