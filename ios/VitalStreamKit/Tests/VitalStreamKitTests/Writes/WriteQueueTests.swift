import Foundation
import Testing
@testable import VitalStreamKit

@MainActor
struct WriteQueueTests {
    let fixture = WriteFixture()
    let device = FakeQueueDevice()
    let applier = RecordingApplier()
    let owner = StubOwner()
    let ledger = WriteLedger(url: nil)
    let queue: WriteQueue

    init() {
        queue = WriteQueue(
            client: WriteQueueClient(device: device), verifier: fixture.verifier, ledger: ledger, applier: applier,
            owner: owner, now: { WriteFixture.now })
    }

    private func offer(_ spec: WriteFixture.Spec = .init()) async throws -> UUID {
        device.state.withLock { $0.items.append(try! fixture.item(spec)) }
        await queue.poll(fixture.context)
        return spec.id
    }

    private var acks: [(id: String, body: [String: Any])] {
        device.state.withLock { $0.acks }
    }

    private var restricted: WriteFixture.Spec {
        var spec = WriteFixture.Spec()
        spec.type = "HKQuantityTypeIdentifierBloodGlucose"
        spec.tier = "restricted"
        spec.confirmation = "every"
        spec.value = 100
        spec.unit = "mg/dL"
        return spec
    }

    @Test func aFirstUseItemWaitsThenAppliesAfterTheOwnerConfirms() async throws {
        let id = try await offer()
        #expect(queue.pending.map(\.id) == [id])
        #expect(applier.applied.withLock { $0 }.isEmpty && acks.isEmpty)
        await queue.confirm(id)
        #expect(queue.pending.isEmpty && applier.applied.withLock { $0.count } == 1)
        #expect(acks.count == 1 && acks[0].body["outcome"] as? String == "applied")
        #expect(ledger.hasConfirmed(credential: WriteFixture.credential, type: "HKQuantityTypeIdentifierBodyMass", operation: "create"))
    }

    @Test func laterStandardItemsOfTheSamePairApplyWithoutAsking() async throws {
        let first = try await offer()
        await queue.confirm(first)
        _ = try await offer()
        #expect(queue.pending.isEmpty)
        #expect(applier.applied.withLock { $0.count } == 2)
    }

    @Test func aRestrictedItemAlwaysNeedsFaceIDAndNeverAutoApplies() async throws {
        let first = try await offer(restricted)
        owner.allows = false
        await queue.confirm(first)
        #expect(queue.pending.count == 1 && applier.applied.withLock { $0.isEmpty } && queue.failure != nil)
        owner.allows = true
        await queue.confirm(first)
        _ = try await offer(restricted)
        #expect(queue.pending.count == 1)
        #expect(applier.applied.withLock { $0.count } == 1)
    }

    @Test func decliningReportsDeclinedAndNeverWrites() async throws {
        let id = try await offer()
        await queue.decline(id)
        #expect(applier.applied.withLock { $0.isEmpty })
        #expect(acks[0].body["reason"] as? String == "declined")
        // Handed out again (e.g. an old row set back to pending): reported again, never asked again.
        await queue.poll(fixture.context)
        #expect(queue.pending.isEmpty && acks.count == 2)
    }

    @Test func anAppliedItemIsNeverAppliedTwice() async throws {
        let id = try await offer()
        await queue.confirm(id)
        await queue.poll(fixture.context)
        await queue.poll(fixture.context)
        #expect(applier.applied.withLock { $0.count } == 1)
        #expect(queue.pending.isEmpty)
        #expect(acks.allSatisfy { $0.body["outcome"] as? String == "applied" })
    }

    @Test func aBadItemIsRejectedAndNeverShown() async throws {
        let stranger = WriteFixture()
        device.state.withLock { $0.items.append(try! stranger.item()) }
        await queue.poll(fixture.context)
        #expect(queue.pending.isEmpty && acks.count == 1)
        #expect(acks[0].body["reason"] as? String == "bad-signature")
    }

    @Test func aBlockedItemIsRejectedAsNotAllowed() async throws {
        var spec = restricted
        spec.type = "HKQuantityTypeIdentifierInsulinDelivery"
        _ = try await offer(spec)
        #expect(queue.pending.isEmpty && applier.applied.withLock { $0.isEmpty })
        #expect(acks[0].body["reason"] as? String == "not-allowed")
    }

    @Test func anExpiredItemIsIgnoredQuietly() async throws {
        var spec = WriteFixture.Spec()
        spec.expiresAtMs = Int64(WriteFixture.now.timeIntervalSince1970 * 1000) - 5
        _ = try await offer(spec)
        #expect(queue.pending.isEmpty && acks.isEmpty)
    }

    @Test func aFailedReportIsRepeatedByTheNextPoll() async throws {
        device.state.withLock { $0.failAcks = true }
        let id = try await offer()
        await queue.confirm(id)
        #expect(acks.isEmpty)
        device.state.withLock { $0.failAcks = false; $0.items = [] }
        await queue.poll(fixture.context)
        #expect(acks.count == 1 && applier.applied.withLock { $0.count } == 1)
    }

    @Test func aHealthKitRefusalIsReportedWithItsReason() async throws {
        applier.result.withLock { $0 = .failure(.targetMismatch) }
        let id = try await offer()
        await queue.confirm(id)
        #expect(acks[0].body["reason"] as? String == "target-mismatch")
        #expect(!ledger.hasConfirmed(credential: WriteFixture.credential, type: "HKQuantityTypeIdentifierBodyMass", operation: "create"))
    }

    @Test func anItemThatExpiresWhileWaitingIsDroppedAtConfirmation() async throws {
        let clock = Locked(WriteFixture.now)
        let late = WriteQueue(
            client: WriteQueueClient(device: device), verifier: fixture.verifier, ledger: ledger, applier: applier,
            owner: owner, now: { clock.withLock { $0 } })
        device.state.withLock { $0.items.append(try! fixture.item()) }
        await late.poll(fixture.context)
        clock.withLock { $0 = $0.addingTimeInterval(7200) }
        await late.confirm(try #require(late.pending.first).id)
        #expect(late.pending.isEmpty && applier.applied.withLock { $0.isEmpty })
    }

    @Test func theSameItemFetchedTwiceWhileWaitingShowsOnce() async throws {
        _ = try await offer()
        await queue.poll(fixture.context)
        #expect(queue.pending.count == 1)
    }

    @Test func whatWaitedForAnotherPairingIsForgotten() async throws {
        _ = try await offer()
        let other = WriteContext(userId: UUID(), deviceId: UUID(), queueSigningKey: fixture.context.queueSigningKey)
        device.state.withLock { $0.items = [] }
        await queue.poll(other)
        #expect(queue.pending.isEmpty)
    }
}
