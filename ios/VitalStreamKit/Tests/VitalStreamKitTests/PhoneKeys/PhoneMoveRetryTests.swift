import CryptoKit
import Foundation
import Testing
@testable import VitalStreamKit

/// The move when the server does not allow it, when the reply to the change 2 is lost, and when an earlier move left a
/// change 2 that never took effect.
final class PhoneMoveRetryTests {
    private let fixture: SyncFixture
    private let server: FakeMoveServer
    private let folder = SlotFolder()

    init() throws {
        fixture = try SyncFixture()
        server = FakeMoveServer(fixture.server)
    }

    deinit {
        folder.remove()
    }

    @Test func anAccountTheServerDoesNotAllow_StopsBeforeTheHandoff() async throws {
        server.allowed.withLock { $0 = false }
        #expect(try await flow.isAllowed() == false)
        let offer = try PhoneMoveTestKit.offer(fixture, account: FakeSyncServer.userId)
        await #expect(throws: PhoneMoveRefusal.notAllowed) { _ = try await self.flow.prepare(offer) }
        server.allowed.withLock { $0 = true }
        #expect(try await flow.isAllowed())
    }

    @Test func aLostReply_IsTheMoveDone_WhenTheServerNamesTheChange2AsThisPhonesHead() async throws {
        let prepared = try await flow.prepare(try PhoneMoveTestKit.offer(fixture, account: FakeSyncServer.userId))
        let slots = try folder.store()
        try PhoneMoveFlow.startSlot(prepared, in: slots)
        server.reply.withLock { $0 = .lost }
        try await PhoneMoveTestKit.finishSayingYes(flow, prepared, slots: slots, keyStore: keyStore)
        #expect(try slots.update(FakeSyncServer.userId) { $0.unconfirmed }.isEmpty)
    }

    @Test func aFailedSend_WaitsUntilTheServerNamesIt_AndANewMoveSetsAsideAChange2ThatNeverTookEffect() async throws {
        let first = try await flow.prepare(try PhoneMoveTestKit.offer(fixture, account: FakeSyncServer.userId))
        let slots = try folder.store()
        try PhoneMoveFlow.startSlot(first, in: slots)
        server.reply.withLock { $0 = .failed }
        await #expect(throws: URLError.self) {
            try await PhoneMoveTestKit.finishSayingYes(self.flow, first, slots: slots, keyStore: self.keyStore)
        }
        let waiting = try slots.update(FakeSyncServer.userId) { $0.unconfirmed }
        #expect(waiting.count == 1)
        #expect(try await flow.settle(FakeSyncServer.userId, in: slots, now: FakeSyncServer.now) == false)

        try PhoneMoveFlow.startSlot(first, in: slots)
        #expect(try slots.update(FakeSyncServer.userId) { $0.unconfirmed } == waiting)
        let second = try await flow.prepare(try PhoneMoveTestKit.offer(fixture, account: FakeSyncServer.userId))
        try PhoneMoveFlow.startSlot(second, in: slots)
        #expect(try slots.update(FakeSyncServer.userId) { $0.unconfirmed }.isEmpty)

        server.reply.withLock { $0 = .failed }
        await #expect(throws: URLError.self) {
            try await PhoneMoveTestKit.finishSayingYes(self.flow, second, slots: slots, keyStore: self.keyStore)
        }
        let change2 = try #require(try slots.update(FakeSyncServer.userId) { $0.unconfirmed.last })
        server.head.withLock { $0 = Data(SHA256.hash(data: change2)) }
        #expect(try await flow.settle(FakeSyncServer.userId, in: slots, now: FakeSyncServer.now))
        #expect(try slots.update(FakeSyncServer.userId) { $0.unconfirmed }.isEmpty)
        server.head.withLock { $0 = nil }
        #expect(try await flow.settle(FakeSyncServer.userId, in: slots, now: FakeSyncServer.now))
        #expect(throws: PhoneManifestSigningError.slotExists) { try PhoneMoveFlow.startSlot(second, in: slots) }
    }

    private var flow: PhoneMoveFlow {
        PhoneMoveFlow(
            device: server, gate: ManifestGate(store: fixture.store, device: server, now: { FakeSyncServer.now }),
            record: fixture.record)
    }

    private var keyStore: PhoneRootKeyStore {
        PhoneRootKeyStore(folder: folder.url, sealer: .software(folder.key))
    }
}
