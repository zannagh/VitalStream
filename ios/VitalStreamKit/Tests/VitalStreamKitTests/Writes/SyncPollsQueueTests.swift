import CryptoKit
import Foundation
import Testing
@testable import VitalStreamKit

struct SyncPollsQueueTests {
    private final class Poller: WriteQueuePolling {
        let contexts = Locked<[WriteContext]>([])
        func poll(_ context: WriteContext) async {
            contexts.withLock { $0.append(context) }
        }
    }

    @Test func eachSyncRunPollsTheQueueOnceWithTheVerifiedManifestsKeys() async throws {
        let fixture = try SyncFixture()
        let poller = Poller()
        let engine = SyncEngine(
            store: fixture.store, device: fixture.server, source: FakeHealthSource([:]), states: fixture.states,
            now: { FakeSyncServer.now }, writes: poller, phoneKeys: fixture.phoneKeys)
        _ = try await engine.run()
        let contexts = poller.contexts.withLock { $0 }
        #expect(contexts.count == 1)
        let keys = fixture.server.state.withLock { $0.keys }
        #expect(contexts[0].userId == FakeSyncServer.userId && contexts[0].deviceId == fixture.record.deviceId)
        #expect(contexts[0].queueSigningKey == keys.queueSigning.publicKey.rawRepresentation)
    }

    @Test func aQueueSigningKeyThatIsNotThePinnedOneMeansNoPoll() async throws {
        let fixture = try SyncFixture()
        fixture.change { $0.keys.queueSigning = .init() }
        let poller = Poller()
        let engine = SyncEngine(
            store: fixture.store, device: fixture.server, source: FakeHealthSource([:]), states: fixture.states,
            now: { FakeSyncServer.now }, writes: poller, phoneKeys: fixture.phoneKeys)
        _ = try? await engine.run()
        #expect(poller.contexts.withLock { $0.isEmpty })
    }
}
