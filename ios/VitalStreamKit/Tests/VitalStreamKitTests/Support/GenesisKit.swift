import CryptoKit
import Foundation
import Testing
@testable import VitalStreamKit

/// What a phone holds after its setup, or after a new kit: the manifest as the server holds it and the plan that made it, the
/// slot, and the key store.
struct Genesis {
    /// The newest manifest the server was sent.
    let signed: Data
    let plan: PhoneMovePlan
    let slots: FakeManifestSlots
    let store: PhoneRootKeyStore
}

/// A phone-keyed account as its setup makes it: a genesis signed on a new account's slot, sent to the server, confirmed,
/// with RK stored. What the tests that need a phone holding confirmed keys start from.
enum GenesisKit {
    /// Runs `PhoneSetupFlow.finish` for the fixture's account, the phone's first manifest answered with the owner's yes.
    static func make(
        server: FakeMoveServer, phoneId: UUID, folder: SlotFolder, deviceKey: P256.KeyAgreement.PrivateKey
    ) async throws -> Genesis {
        let userId = FakeSyncServer.userId
        let record = try TestKeys().pairing(deviceId: phoneId, accountId: userId)
        let flow = PhoneSetupFlow(device: server, record: record, now: { FakeSyncServer.now })
        let prepared = PhoneSetupPrepared(
            proof: NoServerManifest(testingOnly: userId), plan: try PhoneMovePlan.genesis(userId: userId, phoneId: phoneId))
        let slots = FakeManifestSlots([userId: PhoneManifestSlot(base: .newAccount)])
        try FilePhoneManifestSlots.prepare(folder.url)
        let store = PhoneRootKeyStore(folder: folder.url, sealer: .software(deviceKey))
        try await finishSayingYes(flow, prepared, slots: slots, keyStore: store)
        let sent = try #require(server.completions.withLock { $0.first })
        let fields = try JSONSerialization.jsonObject(with: sent) as? [String: Any]
        let signed = try #require(Data(base64Encoded: fields?["manifest"] as? String ?? ""))
        return Genesis(signed: signed, plan: prepared.plan, slots: slots, store: store)
    }

    /// The same after one new kit: the keys of the genesis are history keys under the new RK, as after any key change.
    static func renewed(
        server: FakeMoveServer, phoneId: UUID, folder: SlotFolder, deviceKey: P256.KeyAgreement.PrivateKey
    ) async throws -> Genesis {
        let first = try await make(server: server, phoneId: phoneId, folder: folder, deviceKey: deviceKey)
        let pin = try first.slots.update(FakeSyncServer.userId) { slot -> PhoneManifestPin in
            guard case .confirmed(let pin) = slot.base else { throw PhoneManifestSigningError.noSlot }
            return pin
        }
        let kits = FakeKitServer()
        kits.reply.withLock { $0 = .taken }
        let prepared = try PhoneKitRenewal.prepared(pin, try first.store.allKeys(pin: pin, opener: .software(deviceKey)))
        let groups = prepared.recoveryCode.split(separator: "-").map(String.init)
        let typed = Dictionary(uniqueKeysWithValues: prepared.groupsToTypeBack.map { ($0, groups[$0 - 1]) })
        let renewal = PhoneKitRenewal(device: kits, userId: FakeSyncServer.userId)
        let at = FakeSyncServer.now
        do {
            _ = try await renewal.finish(
                prepared, typed: typed, slots: first.slots, keyStore: first.store, clock: SigningClock(now: at, server: at))
        } catch PhoneManifestSigningError.askOwner(let asked) {
            let yes = SigningClock(now: at, server: at, confirmation: asked.answered(atMs: Int64(at.timeIntervalSince1970 * 1000)))
            _ = try await renewal.finish(prepared, typed: typed, slots: first.slots, keyStore: first.store, clock: yes)
        }
        let signed = try #require(kits.renewals.withLock { $0.first })
        return Genesis(signed: signed, plan: prepared.plan, slots: first.slots, store: first.store)
    }

    private static func finishSayingYes(
        _ flow: PhoneSetupFlow, _ prepared: PhoneSetupPrepared, slots: any PhoneManifestSlots, keyStore: PhoneRootKeyStore
    ) async throws {
        let groups = prepared.recoveryCode.split(separator: "-").map(String.init)
        let typed = Dictionary(uniqueKeysWithValues: prepared.groupsToTypeBack.map { ($0, groups[$0 - 1]) })
        do {
            let clock = SigningClock(now: FakeSyncServer.now, server: FakeSyncServer.now)
            try await flow.finish(prepared, typed: typed, slots: slots, keyStore: keyStore, clock: clock)
        } catch PhoneManifestSigningError.askOwner(let asked) {
            let yes = SigningClock(
                now: FakeSyncServer.now, server: FakeSyncServer.now,
                confirmation: asked.answered(atMs: Int64(FakeSyncServer.now.timeIntervalSince1970 * 1000)))
            try await flow.finish(prepared, typed: typed, slots: slots, keyStore: keyStore, clock: yes)
        }
    }
}
