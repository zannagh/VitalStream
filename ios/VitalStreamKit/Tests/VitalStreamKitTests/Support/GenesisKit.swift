import CryptoKit
import Foundation
import Testing
@testable import VitalStreamKit

/// A phone-keyed account as its setup makes it: a genesis signed on a new account's slot, sent to the server, confirmed,
/// with RK stored. What the tests that need a phone holding confirmed keys start from.
enum GenesisKit {
    struct Genesis {
        /// The manifest as the setup sent it.
        let signed: Data
        let plan: PhoneMovePlan
        let slots: FakeManifestSlots
        let store: PhoneRootKeyStore
    }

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
