import CryptoKit
import Foundation
import Testing
@testable import VitalStreamKit

/// Turning context data on from the phone that holds the keys: the location and device keys are made and kept with the
/// other group keys, their seals go to the server before the change 0 that lists them, a lost reply sends the same keys
/// again, and every later plan (a new kit, a move, a grant's change 0) carries the groups on.
final class ContextGroupsActivationTests {
    let kit: ReapprovalKit

    init() throws {
        kit = try ReapprovalKit()
    }

    @Test func turningOn_SendsTheSealsOfNewKeysFirst_ThenAChange0ThatListsThemBesideTheOtherGroups() async throws {
        let moved = try await kit.moved()
        #expect(!moved.pin.listed.contains { SyncEngine.contextGroups.contains($0.group) })

        try await kit.turnOnContext(moved)

        let seals = try kit.seals(0)
        #expect(seals.map(\.target) == ["location", "device"] && seals.allSatisfy { $0.groupEpoch == 1 && $0.sealed.count == 80 })
        let change0 = try kit.manifest(0)
        #expect(change0.change == .none && change0.counter == moved.pin.counter + 1 && change0.keyEpoch == moved.pin.keyEpoch)
        #expect(change0.identityKey == moved.pin.identityKey && change0.phones == [moved.pin.phone] && change0.grants == moved.pin.grants)
        #expect(change0.groups.map(\.group) == (moved.pin.listed.map(\.group) + ["device", "location"]).sorted())
        for seal in seals {
            #expect(change0.groups.contains(ManifestGroupKey(group: seal.target, groupEpoch: 1, publicKey: seal.publicKey)))
        }
        let after = try kit.refreshed(moved)
        #expect(after.pin.counter == change0.counter)
        let keys = try kit.heldKeys(after, groups: ["location", "device"])
        for seal in seals {
            #expect(try keys.groupKey(seal.target, epoch: 1).publicKey.rawRepresentation == seal.publicKey)
        }
    }

    @Test func aLostReply_SendsTheSameKeysAndManifestAgain_AndOnceListedNothingMoreIsSent() async throws {
        let moved = try await kit.moved()
        kit.server.loseNextManifestReply.withLock { $0 = true }
        await #expect(throws: URLError.self) { try await self.kit.turnOnContext(moved) }

        try await kit.turnOnContext(moved)

        #expect(try kit.seals(1) == kit.seals(0))
        let uploads = kit.server.manifestUploads.withLock { $0 }
        #expect(uploads.count == 2 && uploads[0] == uploads[1])
        try await kit.turnOnContext(try kit.refreshed(moved))
        #expect(kit.server.sealUploads.withLock { $0.count } == 2 && kit.server.manifestUploads.withLock { $0.count } == 2)
    }

    @Test func beforeWhatWaitsGoesAgain_TheSealsOfUnlistedKeysGoAgain_SoARefusalForWantOfThemClears() async throws {
        let moved = try await kit.moved()
        try await kit.resendSeals(moved)
        #expect(kit.server.sealUploads.withLock { $0.isEmpty })
        kit.server.refuseNextManifest.withLock { $0 = .status(503) }
        await #expect(throws: APIError.unvouched) { try await self.kit.turnOnContext(moved) }
        kit.server.loseSeals()
        let waiting = try #require(kit.server.manifestUploads.withLock { $0.first })
        await #expect(throws: DeviceSessionError.conflict) {
            _ = try await self.kit.server.send("sync/v1/phone-manifest", method: "POST", body: waiting)
        }

        let pin = try await kit.currentPin(moved)

        #expect(try kit.seals(1) == kit.seals(0))
        #expect(SyncEngine.contextGroups.allSatisfy { group in pin.listed.contains { $0.group == group } })
        try await kit.resendSeals(try kit.refreshed(moved))
        #expect(kit.server.sealUploads.withLock { $0.count } == 2)
    }

    @Test func onlyAPhoneWithTheAccountsKeyFile_HoldsTheKeys() async throws {
        let moved = try await kit.moved()
        #expect(PhoneRootKeyStore.holdsKeys(folder: moved.store.folder, userId: FakeSyncServer.userId))
        #expect(!PhoneRootKeyStore.holdsKeys(folder: moved.store.folder, userId: UUID()))
    }

    @Test func everyLaterPlan_CarriesTheContextGroups() async throws {
        let moved = try await kit.moved()
        try await kit.turnOnContext(moved)
        let on = try kit.refreshed(moved)
        let handoff = try kit.allKeys(on)

        let renewal = try PhoneMovePlan.renewing(pin: on.pin, handoff: handoff)
        let move = try PhoneMovePlan.movingTo(
            phoneId: UUID(), upload: Curve25519.Signing.PrivateKey(), pin: on.pin, oldSigned: Data(), handoff: handoff)
        for plan in [renewal, move] {
            for group in SyncEngine.contextGroups {
                #expect(plan.manifest.groups.contains { $0.group == group && $0.groupEpoch == 2 })
                #expect(plan.seals.contains { $0.target == group && $0.groupEpoch == 1 })
                #expect(plan.seals.contains { $0.target == group && $0.groupEpoch == 2 })
            }
        }
        let grantChange = try CredentialGrantBuilder.next(after: on.pin, adding: nil, dropping: [])
        #expect(grantChange.groups == on.pin.listed && on.pin.listed.contains { $0.group == "location" })
    }

    @Test(arguments: [
        (false, false, false, ContextDataSetting.off), (false, true, true, .off), (true, true, true, .recording),
        (true, true, false, .recording), (true, false, true, .needsAccountOnPhone), (true, false, false, .needsAccountOnWeb),
    ])
    func theSwitch_RecordsOnlyWhileTheAccountListsTheGroups_AndAsksThePhoneOnlyWhenItHoldsTheKeys(
        isOn: Bool, accountAllows: Bool, holdsKeys: Bool, expected: ContextDataSetting
    ) {
        #expect(ContextDataSetting(isOn: isOn, accountAllows: accountAllows, holdsKeys: holdsKeys) == expected)
    }
}
