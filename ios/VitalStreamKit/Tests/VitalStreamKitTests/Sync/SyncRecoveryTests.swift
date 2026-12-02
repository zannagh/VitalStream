import Foundation
import Testing
@testable import VitalStreamKit

/// What the first real backfill showed: anchors must survive a Keychain hiccup, an older state is read again once, and
/// every type gets its recent data early, whatever the history of the others.
struct SyncRecoveryTests {
    private static let heart = "HKQuantityTypeIdentifierHeartRate"
    private static let steps = "HKQuantityTypeIdentifierStepCount"
    let fixture: SyncFixture

    init() throws {
        fixture = try SyncFixture()
    }

    private var state: SyncState? {
        fixture.states.state.withLock { $0 }
    }

    private var sent: [[UUID]] {
        fixture.server.batches.map { $0.samples.map(\.uuid) }
    }

    @Test func aKeychainThatCannotBeReadForAMomentKeepsTheAnchors() async throws {
        let first = FakeHealthSource.sample()
        let second = FakeHealthSource.sample()
        let source = FakeHealthSource([Self.heart: [([first], []), ([second], [])]])
        let engine = fixture.engine(source, device: FlakyKeychainDevice(fixture: fixture))
        #expect(await fixture.stop { _ = try await engine.run() } == .storageUnavailable)
        #expect(state?.historyAnchors[Self.heart] == Data([1]))

        fixture.store.fail(false)
        _ = try await fixture.engine(source).run()
        #expect(sent == [[first.uuid], [second.uuid]])
    }

    @Test func aStateOfTheFirstVersionIsReadAgainOnceAndKeepsItsSalt() async throws {
        let salt = Data(repeating: 7, count: 32)
        let old = """
            {"deviceId":"\(fixture.record.deviceId.uuidString)","sourceSalt":"\(salt.base64EncodedString())",
             "anchors":{"\(Self.heart)":"AQ=="},"lastCompleted":1000}
            """
        try fixture.states.save(try JSONDecoder().decode(SyncState.self, from: Data(old.utf8)))
        let sample = FakeHealthSource.sample()
        let source = FakeHealthSource([Self.heart: [([sample], [])]])

        #expect(try await fixture.engine(source).run().uploaded == 1)
        #expect(sent == [[sample.uuid]])
        #expect(state?.scan == SyncState.currentScan)
        #expect(state?.sourceSalt == salt)
        #expect(state?.windowStart == FakeSyncServer.now.addingTimeInterval(-SyncState.recentWindow))

        // Once only: the next run goes on from the new anchors.
        #expect(try await fixture.engine(source).run().uploaded == 0)
    }

    @Test func everyTypeSendsItsRecentDataFirstAndTheHistoryInTurns() async throws {
        let recentSteps = FakeHealthSource.sample(Self.steps)
        let recentHeart = FakeHealthSource.sample()
        let stepPages = (0..<3).map { _ in [FakeHealthSource.sample(Self.steps)] }
        let heartPage = FakeHealthSource.sample()
        let source = FakeHealthSource(
            [Self.steps: stepPages.map { ($0, []) }, Self.heart: [([heartPage], [])]],
            recent: [Self.steps: [([recentSteps], [])], Self.heart: [([recentHeart], [])]])

        _ = try await fixture.engine(source).run()

        #expect(sent == [
            [recentSteps.uuid], [recentHeart.uuid],
            [stepPages[0][0].uuid], [heartPage.uuid],
            [stepPages[1][0].uuid], [stepPages[2][0].uuid],
        ])
        #expect(fixture.server.batches.map(\.group) == ["activity", "vitals", "activity", "vitals", "activity", "activity"])
        #expect(state?.recentAnchors == [Self.steps: Data([1]), Self.heart: Data([1])])
    }

    @Test func aRoundKeepsTheGroupsTheServerAcknowledged() async throws {
        let step = FakeHealthSource.sample(Self.steps)
        let heart = FakeHealthSource.sample()
        let source = FakeHealthSource([Self.steps: [([step], [])], Self.heart: [([heart], [])]])
        // The activity batch is stored, the vitals one is refused until later.
        let engine = fixture.engine(source, device: RefuseSecondPost(server: fixture.server))
        #expect(await fixture.stop { _ = try await engine.run() } == .limitReached(until: FakeSyncServer.now.addingTimeInterval(600)))
        #expect(state?.historyAnchors == [Self.steps: Data([1])])
    }
}

/// Accepts the first POST and refuses the second with a long `Retry-After`.
private struct RefuseSecondPost: DeviceRequesting {
    let server: FakeSyncServer

    func send(_ path: String, method: String, body: Data?) async throws -> Data {
        let answer = try await server.send(path, method: method, body: body)
        if method == "POST", server.posts.count == 2 {
            throw APIError.retryLater(after: 600)
        }
        return answer
    }
}
