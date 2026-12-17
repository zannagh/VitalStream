import Foundation
import Testing
@testable import VitalStreamKit

/// When turning context data on does not go through: a refused or failed seal upload, a refused change 0, and a seal
/// row the server lost. Every flow that sends what waits in the slot (a grant's approval, a new kit) sends the seals of
/// keys not listed yet first; a change 0 the intake refuses for good is dropped, never the keys, so the next try sends the
/// same keys and nothing stays blocked.
final class ContextGroupsRefusalTests {
    let kit: ReapprovalKit

    init() throws {
        kit = try ReapprovalKit()
    }

    @Test(arguments: [409, 403, 503])
    func aSealUploadThatDoesNotGoThrough_SignsNothing_AndTheNextTrySendsTheSameKeys(status: Int) async throws {
        let held = try await kit.held()
        kit.server.refuseNextSeals.withLock { $0 = status }
        await #expect(throws: (any Error).self) { try await self.kit.turnOnContext(held) }
        #expect(kit.server.manifestUploads.withLock { $0.isEmpty })

        try await kit.turnOnContext(held)

        #expect(try kit.seals(1) == kit.seals(0))
        #expect(try kit.manifest(0).groups.contains { $0.group == "location" })
    }

    @Test func aGrantsApproval_SendsTheSealsOfUnlistedKeysBeforeAWaitingChange0_SoTheServerTakesIt() async throws {
        let held = try await kit.held()
        kit.server.refuseNextManifest.withLock { $0 = .status(503) }
        await #expect(throws: APIError.unvouched) { try await self.kit.turnOnContext(held) }
        kit.server.loseSeals()

        let pin = try await kit.currentPin(held)

        #expect(try kit.seals(1) == kit.seals(0))
        #expect(pin.counter == held.pin.counter + 1 && pin.listed.contains { $0.group == "device" })
    }

    @Test func aNewKit_SendsTheSealsBeforeAWaitingChange0_AndCarriesTheGroupsItLists() async throws {
        let held = try await kit.held()
        kit.server.refuseNextManifest.withLock { $0 = .status(503) }
        await #expect(throws: APIError.unvouched) { try await self.kit.turnOnContext(held) }
        kit.server.loseSeals()

        let prepared = try await kit.prepareKit(held)

        #expect(try kit.seals(1) == kit.seals(0))
        for group in SyncEngine.contextGroups {
            #expect(prepared.plan.manifest.groups.contains { $0.group == group && $0.groupEpoch == 2 })
        }
    }

    @Test func aNewKit_WhileAKeyNoManifestListsIsInTheKeyFile_ListsOnlyTheListedGroups_AndKeepsTheKeyAsHistory() async throws {
        let held = try await kit.held()
        kit.server.refuseNextSeals.withLock { $0 = 409 }
        await #expect(throws: DeviceSessionError.conflict) { try await self.kit.turnOnContext(held) }
        let made = try kit.seals(0)

        let prepared = try await kit.prepareKit(held)

        #expect(kit.server.manifestUploads.withLock { $0.isEmpty })
        #expect(prepared.plan.manifest.groups.map(\.group).sorted() == held.pin.listed.map(\.group).sorted())
        for seal in made {
            #expect(prepared.plan.seals.contains { $0.target == seal.target && $0.groupEpoch == 1 && $0.publicKey == seal.publicKey })
        }
    }

    @Test func aChange0TheIntakeRefusesForGood_IsDropped_TheKeysStay_AndTheNextTryGoesThrough() async throws {
        let held = try await kit.held()
        kit.server.refuseNextManifest.withLock { $0 = .status(503) }
        await #expect(throws: APIError.unvouched) { try await self.kit.turnOnContext(held) }
        kit.server.refuseNextManifest.withLock { $0 = .intake("Rollback") }

        await #expect(throws: DeviceSessionError.conflict) { _ = try await self.kit.currentPin(held) }

        #expect(try held.slots.update(FakeSyncServer.userId) { $0.unconfirmed.isEmpty })
        #expect(try await kit.currentPin(held).counter == held.pin.counter)
        try await kit.turnOnContext(held)
        let sent = try kit.seals(2)
        #expect(try sent == kit.seals(0))
        #expect(try kit.refreshed(held).pin.listed.contains { $0.group == "location" && $0.publicKey == sent[0].publicKey })
    }

    @Test func aChange0TheServerTookBeforeALostReply_IsConfirmedByTheResend_WhichTheIntakeAnswersWith200() async throws {
        let held = try await kit.held()
        kit.server.loseNextManifestReply.withLock { $0 = true }
        await #expect(throws: URLError.self) { try await self.kit.turnOnContext(held) }
        // The intake would refuse anything new; what it stored already it answers with its head.
        kit.server.refuseNextManifest.withLock { $0 = .intake("Rollback") }

        _ = try await kit.currentPin(held)

        let pin = try kit.refreshed(held).pin
        #expect(pin.counter == held.pin.counter + 1 && pin.listed.contains { $0.group == "location" })
    }
}
