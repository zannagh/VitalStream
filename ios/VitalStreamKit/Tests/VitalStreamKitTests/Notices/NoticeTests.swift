import Foundation
import Testing
@testable import VitalStreamKit

@MainActor
struct NoticeTests {
    private struct Failing: NoticeSource {
        func feed() async throws -> NoticeFeed { throw APIError.status(503) }
        func cancel(_ pending: PendingRequest) async throws {}
    }

    private final class Recorder: DeviceRequesting {
        let calls = Locked<[String]>([])
        let body: Data
        init(_ body: String) { self.body = Data(body.utf8) }
        func send(_ path: String, method: String, body: Data?) async throws -> Data {
            calls.withLock { $0.append("\(method) \(path)") }
            return self.body
        }
    }

    private static let json = """
    {"resetDueAt":null,"deletionDueAt":"2026-12-09T10:00:00Z","phoneUnpairDueAt":"2026-12-10T10:00:00Z","notices":[
    {"id":"00000000-0000-4000-8000-000000000001","kind":"DeviceEnrolled","group":null,
     "device":{"model":"iPhone\\u0007 15","enrolledAt":"2026-12-01T10:00:00.123+00:00"},"credential":null,
     "createdAt":"2026-12-01T10:00:00.5Z","read":false},
    {"id":"00000000-0000-4000-8000-000000000002","kind":"SomethingNew","createdAt":"2026-11-30T10:00:00Z","read":true}]}
    """

    @Test func theFeedDecodesAndTheClientOnlyReads() async throws {
        let device = Recorder(Self.json)
        let feed = try await NoticeClient(device: device).feed()
        #expect(device.calls.withLock { $0 } == ["GET sync/v1/notices"])
        #expect(feed.notices.count == 2 && feed.deletionDueAt != nil && feed.resetDueAt == nil && feed.phoneUnpairDueAt != nil)
        #expect(feed.notices[0].text == "A phone was paired. Phone: iPhone 15.")
        #expect(feed.notices[1].text == "A security event happened.")
    }

    @Test func namesFromTheServerAreShortenedAndCleaned() {
        let long = String(repeating: "x", count: 200)
        let item = NoticeItem(
            id: UUID(), kind: "CredentialCreated", credential: .init(id: UUID(), name: "a\nb" + long), createdAt: Date())
        #expect(item.text.count < 140 && !item.text.contains("\n"))
    }

    @Test func unreadCountDropsAfterTheListWasShown() async {
        let log = SeenNotices()
        let center = NoticeCenter(source: DemoNoticeSource(), log: log)
        await center.load()
        #expect(center.unreadCount == 2)
        center.markShownAsSeen()
        #expect(center.unreadCount == 0)
        #expect(NoticeCenter(source: DemoNoticeSource(), log: log).feed == nil)
    }

    @Test func seenIdsLiveInTheSettingsStoreAndNothingElse() throws {
        let suite = "test.\(UUID().uuidString)"
        let defaults = try #require(UserDefaults(suiteName: suite))
        defer { defaults.removePersistentDomain(forName: suite) }
        let id = UUID()
        SeenNotices(defaults: defaults).insert([id])
        #expect(SeenNotices(defaults: defaults).ids == [id.uuidString])
        SeenNotices(defaults: defaults).forget()
        #expect(SeenNotices(defaults: defaults).ids.isEmpty)
    }

    @Test func aFailedLoadIsShownAsFailedAndKeepsTheOldList() async {
        let center = NoticeCenter(source: Failing(), log: SeenNotices())
        await center.load()
        #expect(center.failed && center.feed == nil && center.unreadCount == 0)
    }

    @Test func groupStatesTellErrorPartlyAskedAndNotAskedApart() {
        #expect(HealthGroupSummary(group: "a", types: 3, asked: 3).state == .asked)
        #expect(HealthGroupSummary(group: "a", types: 3, asked: 1, notAsked: 2).state == .partlyAsked)
        #expect(HealthGroupSummary(group: "a", types: 3, asked: 0, notAsked: 3).state == .notAsked)
        #expect(HealthGroupSummary(group: "a", types: 3, asked: 1, notAsked: 1).state == .unknown)
    }

    @Test func groupSummaryCountsEachAnswer() async {
        let steps = "HKQuantityTypeIdentifierStepCount"
        let heart = "HKQuantityTypeIdentifierHeartRate"
        let inventory = FakeInventory(counts: [:], asked: [steps])
        let rows = await HealthGroupSummary.make(types: [steps, heart, "HKCategoryTypeIdentifierSyntheticUnmapped"], inventory: inventory)
        #expect(rows.map(\.group) == rows.map(\.group).sorted())
        #expect(rows.reduce(0) { $0 + $1.types } == 2 && rows.reduce(0) { $0 + $1.asked } == 1)
        #expect(rows.reduce(0) { $0 + $1.notAsked } == 1)
    }

    // MARK: Review fixes

    private final class Slow: NoticeSource {
        let notice = NoticeItem(id: UUID(), kind: "DeviceEnrolled", createdAt: Date())
        let held = Held()
        func feed() async throws -> NoticeFeed {
            await held.hold()
            return NoticeFeed(notices: [notice])
        }
        func cancel(_ pending: PendingRequest) async throws {}
    }

    @Test func anAnswerThatArrivesAfterUnpairingIsDropped() async {
        let source = Slow()
        let center = NoticeCenter(source: source, log: SeenNotices())
        let started = Task { await center.load() }
        await source.held.waitUntilAsked()
        center.reset()
        source.held.release()
        await started.value
        #expect(center.feed == nil && !center.isLoading && center.unreadCount == 0)
        await center.load()
        #expect(center.feed?.notices.count == 1)
    }

    @Test func resetClearsTheListAndTheErrors() async {
        let center = NoticeCenter(source: DemoNoticeSource(), log: SeenNotices())
        await center.load()
        center.reset()
        #expect(center.feed == nil && !center.failed && !center.cancelFailed)
    }

    private final class Flaky: NoticeSource {
        let fails = Locked(false)
        func feed() async throws -> NoticeFeed {
            if fails.withLock({ $0 }) { throw APIError.status(503) }
            return NoticeFeed(notices: DemoData.notices())
        }
        func cancel(_ pending: PendingRequest) async throws {}
    }

    @Test func aFailedRefreshKeepsTheOldListAndSaysSo() async {
        let source = Flaky()
        let center = NoticeCenter(source: source, log: SeenNotices())
        await center.load()
        source.fails.withLock { $0 = true }
        await center.load()
        #expect(center.failed && center.feed?.notices.count == 3)
        source.fails.withLock { $0 = false }
        await center.load()
        #expect(!center.failed)
    }

    @Test func cancellingSendsTheDeleteAndLoadsAgain() async throws {
        let device = Recorder(Self.json)
        let center = NoticeCenter(source: NoticeClient(device: device), log: SeenNotices())
        await center.cancel(.reset)
        await center.cancel(.deletion)
        await center.cancel(.phoneUnpair)
        #expect(device.calls.withLock { $0 } == [
            "DELETE sync/v1/reset", "GET sync/v1/notices", "DELETE sync/v1/deletion", "GET sync/v1/notices",
            "DELETE sync/v1/unpairing", "GET sync/v1/notices",
        ])
        #expect(center.feed?.deletionDueAt != nil && !center.cancelFailed)
    }

    private struct Refusing: DeviceRequesting {
        func send(_ path: String, method: String, body: Data?) async throws -> Data { throw APIError.status(409) }
    }

    @Test func aRefusedCancelIsShownAndChangesNothing() async {
        let center = NoticeCenter(source: NoticeClient(device: Refusing()), log: SeenNotices())
        await center.cancel(.deletion)
        #expect(center.cancelFailed && center.feed == nil)
    }

    private struct FailingDevice: DeviceRequesting {
        let error: any Error
        func send(_ path: String, method: String, body: Data?) async throws -> Data { throw error }
    }

    private struct NotPending: DeviceRequesting {
        static let body = #"{"notices":[]}"#
        func send(_ path: String, method: String, body: Data?) async throws -> Data {
            if method == "DELETE" { throw APIError.status(404) }
            return Data(Self.body.utf8)
        }
    }

    @Test func aCancelOfSomethingNoLongerPendingCountsAsDone() async {
        let center = NoticeCenter(source: NoticeClient(device: NotPending()), log: SeenNotices())
        await center.cancel(.reset)
        #expect(!center.cancelFailed && center.feed != nil)
    }

    @Test func aServerThatForgotThisPhoneEndsThePairingOnce() async {
        for error: any Error in [DeviceSessionError.unpaired, APIError.unauthorized] {
            let calls = Locked(0)
            let center = NoticeCenter(
                source: NoticeClient(device: FailingDevice(error: error)), log: SeenNotices(), onUnpaired: { calls.withLock { $0 += 1 } })
            await center.cancel(.deletion)
            #expect(calls.withLock { $0 } == 1 && center.feed == nil && !center.cancelFailed)
        }
        let other = Locked(0)
        let center = NoticeCenter(
            source: NoticeClient(device: FailingDevice(error: APIError.status(409))), log: SeenNotices(),
            onUnpaired: { other.withLock { $0 += 1 } })
        await center.cancel(.deletion)
        #expect(other.withLock { $0 } == 0 && center.cancelFailed)
    }

    private final class SlowCancel: NoticeSource {
        let feeds = Locked(0)
        let held = Held()
        func feed() async throws -> NoticeFeed {
            feeds.withLock { $0 += 1 }
            return NoticeFeed(notices: [])
        }
        func cancel(_ pending: PendingRequest) async throws {
            await held.hold()
        }
    }

    @Test func aWipeDuringTheCancelStopsBeforeTheReload() async {
        let source = SlowCancel()
        let center = NoticeCenter(source: source, log: SeenNotices())
        let task = Task { await center.cancel(.reset) }
        await source.held.waitUntilAsked()
        center.reset()
        source.held.release()
        await task.value
        #expect(source.feeds.withLock { $0 } == 0 && center.feed == nil)
    }

    private final class TwoSpeeds: NoticeSource {
        let calls = Locked(0)
        let held = Held()
        let old = NoticeItem(id: UUID(), kind: "GroupRotated", createdAt: Date())
        let new = NoticeItem(id: UUID(), kind: "DeviceEnrolled", createdAt: Date())
        func feed() async throws -> NoticeFeed {
            if calls.withLock({ $0 += 1; return $0 }) == 1 {
                await held.hold()
                return NoticeFeed(notices: [old])
            }
            return NoticeFeed(notices: [new])
        }
        func cancel(_ pending: PendingRequest) async throws {}
    }

    @Test func anOlderLoadNeverOverwritesANewerOne() async {
        let source = TwoSpeeds()
        let center = NoticeCenter(source: source, log: SeenNotices())
        let slow = Task { await center.load() }
        await source.held.waitUntilAsked()
        await center.cancel(.reset)
        source.held.release()
        await slow.value
        #expect(center.feed?.notices.map(\.id) == [source.new.id] && !center.isLoading)
    }

    // MARK: Demo isolation

    private final class Counting: URLProtocol {
        static let seen = Locked(0)
        override class func canInit(with request: URLRequest) -> Bool { seen.withLock { $0 += 1 }; return false }
    }

    @Test func theDemoTouchesNoSettingsNoNetworkAndNoStore() async {
        URLProtocol.registerClass(Counting.self)
        defer { URLProtocol.unregisterClass(Counting.self) }
        Counting.seen.withLock { $0 = 0 }
        let before = UserDefaults.standard.dictionaryRepresentation().filter { $0.key.hasPrefix("notices") || $0.key.hasPrefix("sync") }
        let center = NoticeCenter(source: DemoNoticeSource(), log: SeenNotices())
        await center.load()
        await center.cancel(.reset)
        center.markShownAsSeen()
        center.reset()
        let after = UserDefaults.standard.dictionaryRepresentation().filter { $0.key.hasPrefix("notices") || $0.key.hasPrefix("sync") }
        #expect(NSDictionary(dictionary: before).isEqual(to: after))
        #expect(Counting.seen.withLock { $0 } == 0)
        #expect(DemoData.server.hasSuffix(".invalid"))
    }

    /// The demo screens must not reach for anything that holds real data or the network. Checked on the source: the
    /// views are in the app target, which this package cannot import.
    @Test func demoSourcesNameNoRealServiceOrStore() throws {
        let demo = URL(fileURLWithPath: #filePath)
            .deletingLastPathComponent().deletingLastPathComponent().deletingLastPathComponent()
            .deletingLastPathComponent().deletingLastPathComponent()
            .appendingPathComponent("VitalStream/Demo")
        let files = try FileManager.default.contentsOfDirectory(at: demo, includingPropertiesForKeys: nil)
            .filter { $0.pathExtension == "swift" }
        #expect(files.count >= 2)
        let banned = ["AppServices", "HealthKit", "HKHealthStore", "URLSession", "Keychain", "UserDefaults",
                      "PairingStore", "DeviceSession", "CredentialStore", "BGTaskScheduler", "NoticeClient"]
        for file in files {
            let code = try String(contentsOf: file, encoding: .utf8).split(separator: "\n")
                .filter { !$0.trimmingCharacters(in: .whitespaces).hasPrefix("//") }
            let text = code.joined(separator: "\n")
            for word in banned {
                #expect(!text.contains(word), "\(file.lastPathComponent) names \(word)")
            }
        }
    }
}
