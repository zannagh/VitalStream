import CryptoKit
import Foundation
import Testing
@testable import VitalStreamKit

/// A new kit on the phone after a move: every key of the epoch opens, the change 4 follows the phone's pin and keeps the
/// phone, the new RK is stored only once the server took it, and a refusal keeps the old keys and sets the change aside.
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
        let (slots, store, pin, oldRoot) = try await moved()
        let server = FakeKitServer()
        let renewal = PhoneKitRenewal(device: server, userId: FakeSyncServer.userId)
        let keys = try store.allKeys(pin: pin, opener: .software(deviceKey))
        #expect(keys.groups.count > pin.listed.count)
        let prepared = try PhoneKitRenewal.prepared(pin, keys)
        #expect(prepared.kitKeyEpoch == pin.keyEpoch + 1 && prepared.kitCounter == pin.counter + 1)

        server.refuse.withLock { $0 = true }
        await #expect(throws: PhoneRecoveryRefusal.refused) {
            try await self.finishSayingYes(renewal, prepared, slots, store)
        }
        #expect(try slots.update(FakeSyncServer.userId) { $0.unconfirmed }.isEmpty)
        #expect(try store.rootKey(userId: FakeSyncServer.userId, opener: .software(deviceKey)) == oldRoot)

        server.refuse.withLock { $0 = false }
        try await finishSayingYes(renewal, prepared, slots, store)
        let sent = try #require(server.renewals.withLock { $0.first })
        guard let body = try JSONSerialization.jsonObject(with: sent) as? [String: Any],
              let text = body["manifest"] as? String, let manifest = Data(base64Encoded: text)
        else {
            Issue.record("no manifest sent")
            return
        }
        let check = try PhoneManifestVerifier.verify(manifest, against: pin, now: FakeSyncServer.now)
        #expect(check.manifest.change == .rotationForCause)
        #expect(check.manifest.phones.map(\.phoneId) == [pin.phone.phoneId])
        #expect(try store.rootKey(userId: FakeSyncServer.userId, opener: .software(deviceKey)) == prepared.plan.keys.rootKey)
        let confirmed = try slots.update(FakeSyncServer.userId) { slot -> PhoneManifestPin? in
            guard case .confirmed(let now) = slot.base, slot.unconfirmed.isEmpty else { return nil }
            return now
        }
        #expect(confirmed?.keyEpoch == pin.keyEpoch + 1)
    }

    private func moved() async throws -> (FakeManifestSlots, PhoneRootKeyStore, PhoneManifestPin, SymmetricKey) {
        let server = FakeMoveServer(fixture.server)
        let gate = ManifestGate(store: fixture.store, device: server, now: { FakeSyncServer.now })
        let flow = PhoneMoveFlow(device: server, gate: gate, record: fixture.record)
        let prepared = try await flow.prepare(try PhoneMoveTestKit.offer(fixture, account: FakeSyncServer.userId))
        let slots = FakeManifestSlots([
            FakeSyncServer.userId: PhoneManifestSlot(base: .serverKeys(signed: prepared.oldSigned, pin: prepared.oldPin)),
        ])
        try FilePhoneManifestSlots.prepare(folder.url)
        let store = PhoneRootKeyStore(folder: folder.url, sealer: .software(deviceKey))
        try await PhoneMoveTestKit.finishSayingYes(flow, prepared, slots: slots, keyStore: store)
        let pin = try slots.update(FakeSyncServer.userId) { slot -> PhoneManifestPin in
            guard case .confirmed(let pin) = slot.base else { throw PhoneManifestSigningError.noSlot }
            return pin
        }
        return (slots, store, pin, prepared.plan.keys.rootKey)
    }

    private func finishSayingYes(
        _ renewal: PhoneKitRenewal, _ prepared: PhoneKitRenewalPrepared, _ slots: FakeManifestSlots, _ store: PhoneRootKeyStore
    ) async throws {
        let groups = prepared.recoveryCode.split(separator: "-").map(String.init)
        let typed = Dictionary(uniqueKeysWithValues: prepared.groupsToTypeBack.map { ($0, groups[$0 - 1]) })
        let clock = SigningClock(now: FakeSyncServer.now, server: FakeSyncServer.now)
        do {
            try await renewal.finish(prepared, typed: typed, slots: slots, keyStore: store, clock: clock)
        } catch PhoneManifestSigningError.askOwner(let asked) {
            let yes = SigningClock(
                now: FakeSyncServer.now, server: FakeSyncServer.now,
                confirmation: asked.answered(atMs: Int64(FakeSyncServer.now.timeIntervalSince1970 * 1000)))
            try await renewal.finish(prepared, typed: typed, slots: slots, keyStore: store, clock: yes)
        }
    }
}
