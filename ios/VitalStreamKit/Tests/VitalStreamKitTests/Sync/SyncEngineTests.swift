import CryptoKit
import Foundation
import Testing
@testable import VitalStreamKit

struct SyncEngineTests {
    private static let heart = "HKQuantityTypeIdentifierHeartRate"
    private static let steps = "HKQuantityTypeIdentifierStepCount"
    let fixture: SyncFixture

    init() throws {
        fixture = try SyncFixture()
    }

    private var anchors: [String: Data] {
        fixture.states.state.withLock { $0?.historyAnchors ?? [:] }
    }

    private func oneSample() -> FakeHealthSource {
        FakeHealthSource([Self.heart: [([FakeHealthSource.sample()], [])]])
    }

    private func run(_ source: FakeHealthSource) async -> SyncStop? {
        await fixture.stop { _ = try await fixture.engine(source).run() }
    }

    @Test func nothingIsReadOrSentUnderAQueueSigningKeyThatIsNotThePinnedOne() async {
        fixture.change { $0.keys.queueSigning = .init() }
        let source = oneSample()
        #expect(await run(source) == .queueSigningKeyChanged)
        #expect(source.queries.isEmpty)
        #expect(fixture.server.posts.isEmpty)
    }

    @Test func samplesAreSealedPerGroupAndOpenWithTheGroupKey() async throws {
        let sample = FakeHealthSource.sample()
        let source = FakeHealthSource([
            Self.heart: [([sample], [])], Self.steps: [([FakeHealthSource.sample(Self.steps)], [])],
        ])
        #expect(try await fixture.engine(source).run().uploaded == 2)
        #expect(fixture.server.batches.map(\.group) == ["activity", "vitals"])
        let batch = try #require(fixture.server.batches.last)
        let sealed = SealedDataKey(
            encapsulatedKey: batch.dataKey.hpkeEnc, wrappedKey: batch.dataKey.wrappedDek,
            commitTag: batch.dataKey.commitTag)
        let key = try DataKeySealer.open(
            sealed,
            groupKey: try #require(fixture.server.state.withLock { $0.keys.groups["vitals"] }),
            context: DataKeyContext(userId: FakeSyncServer.userId, group: "vitals", groupEpoch: 1))
        let sent = try #require(batch.samples.first)
        let aad = SampleAAD(
            userId: FakeSyncServer.userId, sampleUUID: sample.uuid, type: Self.heart, startMicros: 1_000_001,
            endMicros: 2_000_002, sourceId: sent.sourceId, payloadVersion: 1)
        let plaintext = try SamplePayloadCipher.open(sent.nonce + sent.ciphertext, aad: aad, dataKey: key)
        #expect(try JSONDecoder().decode(SamplePayload.self, from: plaintext) == sample.payload)
    }

    @Test func batchesKeepTheServersLimits() async throws {
        let many = (0..<501).map { _ in FakeHealthSource.sample() }
        let large = (0..<40).map { _ in FakeHealthSource.sample(padding: 60_000) }
        let oversized = FakeHealthSource.sample(padding: 70_000)
        let source = FakeHealthSource([Self.heart: [(many, []), (large + [oversized], [])]])
        _ = try await fixture.engine(source).run()
        let batches = fixture.server.batches
        #expect(batches.allSatisfy { $0.samples.count <= 500 })
        #expect(batches.allSatisfy { $0.samples.reduce(0) { $0 + $1.ciphertext.count } <= 1024 * 1024 })
        // The oversized sample is sent without its metadata.
        #expect(batches.reduce(0) { $0 + $1.samples.count } == 542)
        #expect(Set(batches.map(\.dataKey.hpkeEnc)).count == batches.count)
    }

    @Test func historyComesInPagesAndDeletionsAreTombstones() async throws {
        let gone = (0..<501).map { _ in UUID() }
        let source = FakeHealthSource([
            Self.heart: [([FakeHealthSource.sample()], []), ([FakeHealthSource.sample()], gone)],
        ])
        let report = try await fixture.engine(source).run()
        #expect(report == SyncReport(uploaded: 2, deleted: 501))
        #expect(fixture.server.posts.filter { $0.path.hasSuffix("deletes") }.count == 2)
        #expect(anchors[Self.heart] == Data([2]))
        #expect(source.historyQueries.count == 3)
    }

    @Test func aRetrySendsTheSameBytes() async throws {
        fixture.change { $0.postFailures = [URLError(.networkConnectionLost), APIError.retryLater(after: 2)] }
        _ = try await fixture.engine(oneSample()).run()
        let bodies = fixture.server.posts.map(\.body)
        #expect(bodies.count == 3)
        #expect(Set(bodies).count == 1)
    }

    @Test func theAnchorStaysUntilTheServerAcknowledged() async throws {
        let source = oneSample()
        fixture.change { $0.postFailures = [APIError.retryLater(after: 3600)] }
        let until = FakeSyncServer.now.addingTimeInterval(3600)
        #expect(await run(source) == .limitReached(until: until))
        #expect(anchors.isEmpty)
        let salt = fixture.states.state.withLock { $0?.sourceSalt }
        // Until then nothing is read or sent, however often a trigger fires.
        let posts = fixture.server.posts.count
        #expect(await run(source) == .limitReached(until: until))
        #expect(fixture.server.posts.count == posts)
        fixture.advance(by: 3601)
        #expect(await run(source) == nil)
        #expect(fixture.states.state.withLock { $0?.pausedUntil } == nil)
        #expect(anchors[Self.heart] == Data([1]))
        let sent = fixture.server.batches.map { $0.samples.map(\.uuid) }
        #expect(sent.count == 2 && sent.first == sent.last)
        #expect(fixture.states.state.withLock { $0?.sourceSalt } == salt)
    }

    @Test func aStaleGroupEpochIsSealedAgainUnderTheNewKeys() async throws {
        fixture.change { $0.postFailures = [DeviceSessionError.conflict] }
        // The rotation lands between the first manifest and the upload.
        _ = try await fixture.engine(oneSample(), device: RotatingKeys(server: fixture.server)).run()
        #expect(fixture.server.batches.map(\.groupEpoch) == [1, 2])
        #expect(Set(fixture.server.batches.map(\.batchId)).count == 2)
    }

    @Test func aConflictWithUnchangedKeysStops() async {
        fixture.change { $0.postFailures = [APIError.status(409)] }
        #expect(await run(oneSample()) == .conflict)
        #expect(anchors.isEmpty)
    }

    @Test func aFullStorageAlsoPausesForADay() async {
        fixture.change { $0.postFailures = [APIError.status(413)] }
        #expect(await run(oneSample()) == .storageFull)
        #expect(fixture.states.state.withLock { $0?.pausedUntil } == FakeSyncServer.now.addingTimeInterval(86400))
        #expect(anchors.isEmpty)
    }

    @Test func anotherPairingsStateStartsOver() async throws {
        var old = SyncState(deviceId: UUID(), now: FakeSyncServer.now)
        old.historyAnchors[Self.heart] = Data([9])
        try fixture.states.save(old)
        #expect(try await fixture.engine(oneSample()).run().uploaded == 1)
    }
}
