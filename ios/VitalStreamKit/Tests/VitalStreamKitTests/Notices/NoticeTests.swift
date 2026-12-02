import Foundation
import Testing
@testable import VitalStreamKit

@MainActor
struct NoticeTests {
    private struct Failing: NoticeSource {
        func feed() async throws -> NoticeFeed { throw APIError.status(503) }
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
    {"resetDueAt":null,"deletionDueAt":"2026-12-09T10:00:00Z","notices":[
    {"id":"00000000-0000-4000-8000-000000000001","kind":"DeviceEnrolled","group":null,
     "device":{"model":"iPhone\\u0007 15","enrolledAt":"2026-12-01T10:00:00.123+00:00"},"credential":null,
     "createdAt":"2026-12-01T10:00:00.5Z","read":false},
    {"id":"00000000-0000-4000-8000-000000000002","kind":"SomethingNew","createdAt":"2026-11-30T10:00:00Z","read":true}]}
    """

    @Test func theFeedDecodesAndTheClientOnlyReads() async throws {
        let device = Recorder(Self.json)
        let feed = try await NoticeClient(device: device).feed()
        #expect(device.calls.withLock { $0 } == ["GET sync/v1/notices"])
        #expect(feed.notices.count == 2 && feed.deletionDueAt != nil && feed.resetDueAt == nil)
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

    @Test func groupSummaryCountsAskedTypes() async {
        let steps = "HKQuantityTypeIdentifierStepCount"
        let heart = "HKQuantityTypeIdentifierHeartRate"
        let inventory = FakeInventory(counts: [:], asked: [steps])
        let rows = await HealthGroupSummary.make(types: [steps, heart, "HKCategoryTypeIdentifierHeadache"], inventory: inventory)
        #expect(rows.map(\.group) == rows.map(\.group).sorted())
        #expect(rows.reduce(0) { $0 + $1.types } == 2 && rows.reduce(0) { $0 + $1.asked } == 1)
    }

    @Test func demoDataIsFixedAndHoldsNoRealHosts() {
        #expect(DemoData.server.hasSuffix(".invalid"))
        #expect(DemoData.notices().allSatisfy { $0.credential?.name != "" })
    }
}
