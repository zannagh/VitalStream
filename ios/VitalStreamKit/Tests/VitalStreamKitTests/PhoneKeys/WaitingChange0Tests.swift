import Foundation
import Testing
@testable import VitalStreamKit

/// What waits in the slot is dropped only when the phone manifest intake itself refused it for good and a head read with
/// a 200 names none of it. A refusal that may not come from the intake (the device middleware's 409 or 400, a proxy's
/// 403), a reason that passes with time or is unknown, and a head the server does not answer with a 200 all leave it
/// waiting. A grant's stop the phone drops shows on the key's screen.
final class WaitingChange0Tests {
    let kit: ReapprovalKit

    init() throws {
        kit = try ReapprovalKit()
    }

    @Test(arguments: [409, 403, 400])
    func aRefusalWithoutTheIntakesReason_LeavesTheChangeWaiting_AndTheNextTryGoesThrough(status: Int) async throws {
        let held = try await waitingChange0()
        kit.server.refuseNextManifest.withLock { $0 = .status(status) }

        await #expect(throws: (any Error).self) { _ = try await self.kit.currentPin(held) }

        #expect(try waiting(held) == 1)
        let pin = try await kit.currentPin(held)
        #expect(pin.counter == held.pin.counter + 1 && pin.listed.contains { $0.group == "location" })
    }

    @Test(arguments: ["Frozen", "ClockAhead", "seals", "SomethingNew"])
    func anIntakeReasonThatCanPassLaterOrIsUnknown_LeavesTheChangeWaiting(reason: String) async throws {
        let held = try await waitingChange0()
        kit.server.refuseNextManifest.withLock { $0 = .intake(reason) }

        await #expect(throws: DeviceSessionError.conflict) { _ = try await self.kit.currentPin(held) }

        #expect(try waiting(held) == 1)
    }

    @Test(arguments: [404, 503])
    func anIntakeRefusal_WhileTheHeadIsNotReadWithA200_LeavesTheChangeWaiting(status: Int) async throws {
        let held = try await waitingChange0()
        kit.server.refuseNextManifest.withLock { $0 = .intake("Rollback") }
        kit.server.refuseHeadReads.withLock { $0 = status }

        await #expect(throws: DeviceSessionError.conflict) { _ = try await self.kit.currentPin(held) }

        #expect(try waiting(held) == 1)
    }

    @Test func anIntakeRefusalForGood_WithTheHeadReadWithA200_DropsTheChange() async throws {
        let held = try await waitingChange0()
        kit.server.refuseNextManifest.withLock { $0 = .intake("Rollback") }

        await #expect(throws: DeviceSessionError.conflict) { _ = try await self.kit.currentPin(held) }

        #expect(try waiting(held) == 0)
        #expect(try await kit.currentPin(held).counter == held.pin.counter)
    }

    @Test func aGrantsStopTheIntakeRefusedForGood_IsDropped_AndTheKeysScreenSaysTheStopWasNotApplied() async throws {
        var held = try await kit.held()
        let entry = try await kit.listed(groups: ["vitals"])
        try await kit.approve(entry, groups: ["vitals"], held: held)
        held = try kit.refreshed(held)
        #expect(try !kit.proposal(entry, held).stopNotApplied)
        kit.server.refuseNextManifest.withLock { $0 = .status(503) }
        await #expect(throws: APIError.unvouched) { try await self.kit.stop(entry, held: held) }
        kit.server.refuseNextManifest.withLock { $0 = .intake("Rollback") }

        await #expect(throws: DeviceSessionError.conflict) { _ = try await self.kit.currentPin(held) }

        held = try kit.refreshed(held)
        let proposal = try kit.proposal(entry, held)
        #expect(proposal.canStop && proposal.stopNotApplied)
        try await kit.stop(entry, held: held)
        let stopped = try kit.refreshed(held)
        #expect(stopped.pin.grants.isEmpty)
        #expect(try kit.records(stopped).load(entry.id).stopAskedAt == nil)
    }

    // Turning context data on while the server answers 503: its change 0 waits in the slot.
    private func waitingChange0() async throws -> ReapprovalKit.Held {
        let held = try await kit.held()
        kit.server.refuseNextManifest.withLock { $0 = .status(503) }
        await #expect(throws: APIError.unvouched) { try await self.kit.turnOnContext(held) }
        #expect(try waiting(held) == 1)
        return held
    }

    private func waiting(_ held: ReapprovalKit.Held) throws -> Int {
        try held.slots.update(FakeSyncServer.userId) { $0.unconfirmed.count }
    }
}
