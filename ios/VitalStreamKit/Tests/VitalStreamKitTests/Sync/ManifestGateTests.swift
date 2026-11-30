import Foundation
import Testing
@testable import VitalStreamKit

struct ManifestGateTests {
    let fixture: SyncFixture

    init() throws {
        fixture = try SyncFixture()
    }

    private func verify() async -> SyncStop? {
        await fixture.stop { _ = try await fixture.gate.verified(for: fixture.record) }
    }

    @Test func firstUseIsCheckedAgainstThePairingFingerprints() async {
        fixture.change { $0.keys.identity = .init() }
        #expect(await verify() == .manifestRefused(.fingerprintMismatch))
        #expect(!fixture.store.slots.contains(.manifestPin))
    }

    @Test func laterManifestsFollowTheChain() async throws {
        #expect(await verify() == nil)
        fixture.change {
            $0.counter = 2
            $0.keys.rotate()
        }
        let check = try await fixture.gate.verified(for: fixture.record)
        #expect(check.outcome == .identityRotated)
        fixture.change { $0.counter = 1 }
        #expect(await verify() == .manifestRefused(.rollback))
    }

    @Test func aBrokenChainStops() async {
        #expect(await verify() == nil)
        fixture.change {
            $0.counter = 2
            $0.keys.rotate(signed: false)
        }
        #expect(await verify() == .manifestRefused(.brokenChain))
    }

    @Test func aForCauseRotationWaitsForTheOwner() async throws {
        #expect(await verify() == nil)
        let before = try fixture.store.read(.manifestPin)
        fixture.change {
            $0.counter = 2
            $0.keys.rotate(forCause: true)
        }
        guard case .confirmationRequired(let change) = await verify() else {
            Issue.record("expected a confirmation")
            return
        }
        #expect(change.pinnedFingerprint == fixture.record.identityKeyFingerprint)
        #expect(try fixture.store.read(.manifestPin) == before)
        let other = KeyChange(pinnedFingerprint: change.pinnedFingerprint, newFingerprint: Data(count: 32))
        let refused = await fixture.stop { try await fixture.gate.confirm(other, for: fixture.record) }
        #expect(refused == .manifestNotCurrent)
        try await fixture.gate.confirm(change, for: fixture.record)
        #expect(await verify() == nil)
    }

    @Test func anOldStatementIsRefused() async {
        fixture.change { $0.statementAge = SyncFreshness.maxAge + 1 }
        #expect(await verify() == .manifestNotCurrent)
    }

    @Test func anotherQueueSigningKeyIsRefused() async {
        #expect(await verify() == nil)
        fixture.change {
            $0.counter = 2
            $0.keys.queueSigning = .init()
        }
        #expect(await verify() == .queueSigningKeyChanged)
    }

    @Test func anUnreadablePinIsNotAFirstUse() async throws {
        try fixture.store.save(Data("damaged".utf8), in: .manifestPin)
        #expect(await verify() == .storageUnavailable)
    }
}
