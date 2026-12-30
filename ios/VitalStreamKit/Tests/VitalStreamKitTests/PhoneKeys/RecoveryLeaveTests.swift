import CryptoKit
import Foundation
import Testing
@testable import VitalStreamKit

/// Leaving a recovery: what this phone holds decides, never the server; whatever may have been sent is kept, and nothing is
/// left while a step runs.
@MainActor
struct RecoveryLeaveTests {
    private let kit = RecoveredPhoneKit()
    private let user = FakeSyncServer.userId

    private func leaveCase(_ record: PairingRecord) -> RecoveryLeaveCase {
        RecoveryLeaveCase.decide(record, protectedDataAvailable: true) { try kit.folder.store() }
    }

    /// The app is opened and the owner taps "leave".
    private func leave() -> (left: Bool, store: PairingStore) {
        let store = kit.restarted()
        return (store.leaveRecovery(deciding: leaveCase), store)
    }

    @Test func beforeAnythingWasSentLeavingForgetsThePairing() throws {
        defer { kit.remove() }
        let record = try kit.enrolled()
        #expect(leaveCase(record) == .nothingSent)
        let (left, store) = leave()
        #expect(left && store.state == .enterServer)
        #expect(kit.credentials.slots.isEmpty)
    }

    @Test func aSentRecoveryIsNotLeft_AlsoAfterTheServerSaysItWithdrewIt() async throws {
        defer { kit.remove() }
        let held = try await kit.lostPhone()
        let record = try kit.enrolled()
        let server = FakeRecoveryServer(answer: try kit.sealAnswer(held))
        let manifest = try await kit.requestRecovery(held, server: server, record: record)
        #expect(leaveCase(record) == .possiblySent)
        let (left, store) = leave()
        #expect(!left && store.state == .recovering(record))
        #expect(store.notice == PairingTexts.recoveryMayHoldKeys("vitalstream.test"))
        #expect(try kit.credentials.read(.pairing) != nil)

        let cancelled = try await PhoneRecoveryFlow(device: server).cancel(record, in: try kit.folder.store(), now: FakeSyncServer.now)
        #expect(cancelled == .withdrawn)
        // The server says the same when it cannot rule out a takeover, so the change is archived, not dropped.
        let slots = try kit.folder.store()
        #expect(try slots.update(user) { $0.unconfirmed }.isEmpty)
        #expect(try slots.archived(user).map { $0?.unconfirmed } == [[manifest]])
        #expect(leaveCase(record) == .possiblySent)
    }

    @Test func aCancelTheServerDoesNotKnowKeepsTheSignedChange() async throws {
        defer { kit.remove() }
        let held = try await kit.lostPhone()
        let record = try kit.enrolled()
        let server = FakeRecoveryServer(answer: try kit.sealAnswer(held))
        let manifest = try await kit.requestRecovery(held, server: server, record: record)
        server.waits.withLock { $0 = false }
        let cancelled = try await PhoneRecoveryFlow(device: server).cancel(record, in: try kit.folder.store(), now: FakeSyncServer.now)
        #expect(cancelled == .notWaiting)
        #expect(try kit.folder.store().update(user) { $0.unconfirmed } == [manifest])
        #expect(leaveCase(record) == .possiblySent)
    }

    @Test func aConfirmedHandoffWhosePairingWasNotSavedIsNotLeft() async throws {
        defer { kit.remove() }
        let held = try await kit.lostPhone()
        let record = try kit.enrolled()
        _ = try await kit.takeOver(held, server: FakeHandoffServer(answer: try kit.sealAnswer(held)), record: record)
        // Nothing waits in the slot, and the stored pairing still is the recovery device's.
        #expect(try kit.folder.store().update(user) { $0.unconfirmed.isEmpty })
        #expect(leaveCase(record) == .possiblySent)
        #expect(!leave().left)

        // The pairing is lost and the same iPhone enrols again: the slot names its earlier device id.
        let again = PairingRecord(
            server: record.server, deviceId: UUID(), identityKeyFingerprint: Data(),
            queueSigningKeyFingerprint: record.queueSigningKeyFingerprint, pairedAt: record.pairedAt, accountId: user,
            awaitsRecovery: true)
        #expect(leaveCase(again) == .possiblySent)
        // Without that key file the slot is another phone's.
        try FileManager.default.removeItem(at: kit.folder.url.appendingPathComponent(PhoneRootKeyStore.fileName(user)))
        #expect(leaveCase(again) == .nothingSent)
    }

    @Test func aServerThatNamesAnotherAccountChangesNothing() async throws {
        defer { kit.remove() }
        let held = try await kit.lostPhone()
        let record = try kit.enrolled()
        let server = FakeRecoveryServer(answer: try kit.sealAnswer(held))
        let manifest = try await kit.requestRecovery(held, server: server, record: record)
        let foreign = try await kit.anotherAccountsAnswer()
        server.answer.withLock { $0 = foreign }

        #expect(await kit.open(server).look == .tryAgain(PairingTexts.recoveryOtherAccount))
        await #expect(throws: PhoneRecoveryRefusal.notTheAccountsSeal) {
            _ = try await PhoneRecoveryFlow(device: server).cancel(record, in: try kit.folder.store(), now: FakeSyncServer.now)
        }
        #expect(server.cancels.withLock { $0 } == 0)
        #expect(try kit.folder.store().update(user) { $0.unconfirmed } == [manifest])
        #expect(leaveCase(record) == .possiblySent)
    }

    @Test func leavingIsRefusedDuringASend() async throws {
        defer { kit.remove() }
        _ = try kit.enrolled()
        let store = kit.restarted()
        let (answer, server) = AsyncStream.makeStream(of: Void.self)
        let send = Task { try await store.inRecovery { _ in for await _ in answer {} } }
        while !store.isRecoveryBusy {
            await Task.yield()
        }
        #expect(!store.leaveRecovery(deciding: leaveCase))
        #expect(store.notice == PairingTexts.recoveryBusy)
        #expect(!kit.credentials.slots.isEmpty)

        server.finish()
        try await send.value
        #expect(!store.isRecoveryBusy)
        #expect(store.leaveRecovery(deciding: leaveCase))
    }

    @Test func aStepThatWaitedBehindTheEnd_OrWasCancelledWhileItWaited_SendsNothing() async throws {
        defer { kit.remove() }
        _ = try kit.enrolled()
        let store = kit.restarted()
        let (gate, open) = AsyncStream.makeStream(of: Void.self)
        let first = Task { try await store.inRecovery { _ in for await _ in gate {} } }
        while !store.isRecoveryBusy {
            await Task.yield()
        }
        let cancelled = Task { try await store.inRecovery { _ in Issue.record("A cancelled step ran.") } }
        while store.recoveryTurns.waiting.count < 1 {
            await Task.yield()
        }
        let ending = Task { try await store.inRecovery { _ in store.show(.enterServer) } }
        while store.recoveryTurns.waiting.count < 2 {
            await Task.yield()
        }
        let late = Task { try await store.inRecovery { _ in Issue.record("A step ran after the recovery ended.") } }
        while store.recoveryTurns.waiting.count < 3 {
            await Task.yield()
        }
        cancelled.cancel()
        open.finish()
        try await first.value
        await #expect(throws: CancellationError.self) { try await cancelled.value }
        try await ending.value
        await #expect(throws: PhoneRecoveryRefusal.notRecoveryDevice) { try await late.value }
        #expect(!store.isRecoveryBusy)
    }

    @Test func stepsRunOneAfterTheOther() async {
        let turns = RecoveryTurns()
        let order = Locked([Int]())
        let (gate, open) = AsyncStream.makeStream(of: Void.self)
        let first = Task { await turns.run { for await _ in gate {}; order.withLock { $0.append(1) } } }
        while !turns.isTaken {
            await Task.yield()
        }
        let second = Task { await turns.run { order.withLock { $0.append(2) } } }
        for _ in 0..<20 {
            await Task.yield()
        }
        #expect(order.withLock { $0 }.isEmpty)
        open.finish()
        await first.value
        await second.value
        #expect(order.withLock { $0 } == [1, 2])
        #expect(!turns.isTaken)
    }

    @Test func aStoreThatIsLockedForNowOffersNeither_ALostKeyCountsAsSent() throws {
        defer { kit.remove() }
        let record = try kit.enrolled()
        #expect(RecoveryLeaveCase.decide(record, protectedDataAvailable: false) { try kit.folder.store() } == .unavailable)
        for (error, expected) in [
            (PhoneManifestSigningError.slotKeyUnavailable, RecoveryLeaveCase.unavailable), (.slotStoreUnavailable, .unavailable),
            (.slotKeyLost, .possiblySent),
        ] {
            #expect(RecoveryLeaveCase.decide(record, protectedDataAvailable: true) { throw error } == expected)
        }
    }

    @Test func withoutAnAccount_WithOnlyAKeyFile_OrWithASlotThatDoesNotOpen_ItCountsAsSent() throws {
        defer { kit.remove() }
        #expect(leaveCase(try kit.enrolled(byEarlierVersion: true)) == .possiblySent)

        let record = try kit.enrolled()
        let slots = try kit.folder.store()
        let keys = kit.folder.url.appendingPathComponent(PhoneRootKeyStore.fileName(user))
        try Data("{}".utf8).write(to: keys)
        #expect(leaveCase(record) == .possiblySent)

        try FileManager.default.removeItem(at: keys)
        try Data("not a slot".utf8).write(to: slots.file(user))
        #expect(leaveCase(record) == .possiblySent)
    }

    @Test func aSentChangeThatAnotherAttemptReplacedIsArchived_AndStillCounts() async throws {
        defer { kit.remove() }
        let held = try await kit.lostPhone()
        let record = try kit.enrolled()
        let server = FakeRecoveryServer(answer: try kit.sealAnswer(held))
        let manifest = try await kit.requestRecovery(held, server: server, record: record)
        let again = try await PhoneRecoveryFlow(device: server).prepare(
            code: held.plan.keys.recoveryCode, phoneId: record.deviceId, minKeyEpoch: held.plan.manifest.keyEpoch,
            minCounter: held.plan.manifest.counter, now: FakeSyncServer.now)
        let slots = try kit.folder.store()
        try PhoneRecoveryFlow.startSlot(again, in: slots)
        #expect(try slots.update(user) { $0.unconfirmed }.isEmpty)
        #expect(try slots.archived(user).map { $0?.unconfirmed } == [[manifest]])
        #expect(leaveCase(record) == .possiblySent)

        // The same attempt again keeps its slot.
        try PhoneRecoveryFlow.startSlot(again, in: slots)
        #expect(try slots.archived(user).count == 1)
    }
}
