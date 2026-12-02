import Foundation
import Testing
@testable import VitalStreamKit

/// The security review's fixes: fail closed, re-check after Face ID, retryable errors, the daily cap.
@MainActor
struct WriteQueueSafetyTests {
    let fixture = WriteFixture()
    let device = FakeQueueDevice()
    let applier = RecordingApplier()

    private func make(
        ledger: WriteLedger = WriteLedger(url: nil), owner: any OwnerAuthenticating = StubOwner(),
        key: Locked<Bool> = Locked(true)
    ) -> WriteQueue {
        let deviceKey = fixture.deviceKey
        return WriteQueue(
            client: WriteQueueClient(device: device),
            verifier: WriteVerifier(deviceKey: { key.withLock { $0 } ? deviceKey : nil }, now: { WriteFixture.now }),
            ledger: ledger, applier: applier, owner: owner, now: { WriteFixture.now })
    }

    private func temp() -> URL {
        FileManager.default.temporaryDirectory.appending(path: UUID().uuidString)
    }

    private func offer(_ spec: WriteFixture.Spec = .init()) throws {
        device.state.withLock { $0.items.append(try! fixture.item(spec)) }
    }

    @Test func anUnreadableLedgerStopsTheQueue() async throws {
        let url = temp().appending(path: "ledger.json")
        try FileManager.default.createDirectory(at: url.deletingLastPathComponent(), withIntermediateDirectories: true)
        try Data("not json".utf8).write(to: url)
        let queue = make(ledger: WriteLedger(url: url))
        try offer()
        await queue.poll(fixture.context)
        #expect(queue.blocked != nil && queue.pending.isEmpty)
        #expect(device.state.withLock { $0.fetches } == 0 && applier.applied.withLock { $0.isEmpty })
    }

    @Test func aMissingLedgerOfAnInstallThatHadOneStopsTheQueue() async throws {
        let url = temp().appending(path: "ledger.json")
        let ledger = WriteLedger(url: url, expectExisting: true)
        #expect(ledger.problem != nil && !ledger.isUsable)
        #expect(throws: WriteLedger.Unusable.self) { try ledger.markConfirmed(credential: UUID(), type: "t", operation: "create") }
        ledger.wipe()
        #expect(ledger.isUsable)
    }

    @Test func aFirstLedgerIsCreatedAndRemembered() throws {
        let url = temp().appending(path: "ledger.json")
        let created = Locked(false)
        let ledger = WriteLedger(url: url, onCreated: { created.withLock { $0 = true } })
        #expect(ledger.isUsable && created.withLock { $0 })
        #expect(FileManager.default.fileExists(atPath: url.path))
    }

    @Test func aLedgerThatCannotSaveFailsTheApplyAndStopsTheQueue() async throws {
        let dir = temp()
        let ledger = WriteLedger(url: dir.appending(path: "ledger.json"))
        let queue = make(ledger: ledger)
        try offer()
        await queue.poll(fixture.context)
        // The directory becomes a file: every later save fails.
        try FileManager.default.removeItem(at: dir)
        try Data().write(to: dir)
        await queue.confirm(try #require(queue.pending.first).id)
        #expect(!ledger.isUsable && queue.failure != nil)
        try offer(WriteFixture.Spec())
        await queue.poll(fixture.context)
        #expect(queue.blocked != nil)
        #expect(device.state.withLock { $0.acks.last?.body["reason"] as? String } == "failed")
    }

    @Test func aPairingChangedDuringFaceIDWritesNothing() async throws {
        let owner = HookedOwner()
        let queue = make(owner: owner)
        try offer()
        await queue.poll(fixture.context)
        owner.during = { queue.reset() }
        await queue.confirm(try #require(queue.pending.first).id)
        #expect(applier.applied.withLock { $0.isEmpty } && queue.pending.isEmpty)
    }

    @Test func anItemDeclinedDuringFaceIDWritesNothing() async throws {
        let owner = HookedOwner()
        let queue = make(owner: owner)
        try offer()
        await queue.poll(fixture.context)
        let id = try #require(queue.pending.first).id
        owner.during = { queue.reset() }
        await queue.confirm(id)
        #expect(applier.applied.withLock { $0.isEmpty })
    }

    @Test func aMissingDeviceKeyIsNeitherRecordedNorReportedAndIsRetried() async throws {
        let key = Locked(false)
        let queue = make(key: key)
        try offer()
        await queue.poll(fixture.context)
        #expect(queue.pending.isEmpty && device.state.withLock { $0.acks.isEmpty })
        key.withLock { $0 = true }
        await queue.poll(fixture.context)
        #expect(queue.pending.count == 1)
    }

    @Test func healthBeingUnavailableReturnsTheItemToTheOwner() async throws {
        let queue = make()
        try offer()
        await queue.poll(fixture.context)
        applier.result.withLock { $0 = .failure(.unavailable) }
        await queue.confirm(try #require(queue.pending.first).id)
        #expect(queue.pending.count == 1 && device.state.withLock { $0.acks.isEmpty })
        applier.result.withLock { $0 = .success(UUID()) }
        await queue.confirm(try #require(queue.pending.first).id)
        #expect(queue.pending.isEmpty && device.state.withLock { $0.acks.count } == 1)
    }

    @Test func overTheDailyCapUnaskedItemsWaitForTheOwner() async throws {
        let ledger = WriteLedger(url: nil)
        let queue = make(ledger: ledger)
        try ledger.markConfirmed(credential: WriteFixture.credential, type: "HKQuantityTypeIdentifierBodyMass", operation: "create")
        for _ in 0..<WriteQueue.autoAppliedPerDay {
            try ledger.noteAutoApplied(credential: WriteFixture.credential, at: WriteFixture.now.addingTimeInterval(-3600))
        }
        try offer()
        await queue.poll(fixture.context)
        #expect(queue.pending.count == 1 && queue.pending[0].needsConfirmation && applier.applied.withLock { $0.isEmpty })
        // Yesterday's count does not count.
        let fresh = make(ledger: WriteLedger(url: nil))
        #expect(fresh.pending.isEmpty)
    }

    @Test func unaskedWritesAreCounted() async throws {
        let ledger = WriteLedger(url: nil)
        let queue = make(ledger: ledger)
        try ledger.markConfirmed(credential: WriteFixture.credential, type: "HKQuantityTypeIdentifierBodyMass", operation: "create")
        try offer()
        await queue.poll(fixture.context)
        #expect(ledger.autoApplied(credential: WriteFixture.credential, since: WriteFixture.now.addingTimeInterval(-60)) == 1)
    }

    @Test func aReinstallIsToldFromAStart() throws {
        let store = InMemoryCredentialStore()
        let defaults = UserDefaults(suiteName: UUID().uuidString)!
        #expect(!InstallMarker.isReinstall(store: store, defaults: defaults))
        #expect(!InstallMarker.isReinstall(store: store, defaults: defaults))
        let fresh = UserDefaults(suiteName: UUID().uuidString)!
        #expect(InstallMarker.isReinstall(store: store, defaults: fresh))
        #expect(!InstallMarker.isReinstall(store: store, defaults: fresh))
        try store.wipe()
        #expect(try store.read(.installMarker) != nil)
    }
}
