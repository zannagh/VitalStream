import Foundation
import Testing
@testable import VitalStreamKit

struct CrashBreadcrumbTests {
    private let url = URL.temporaryDirectory.appending(path: "vs-breadcrumb-\(UUID().uuidString).json")

    @Test func onlyUnfinishedStepsAreShownAndOnlyOnce() throws {
        defer { try? FileManager.default.removeItem(at: url) }
        let crashed = CrashBreadcrumb(url: url)
        #expect(crashed.unfinished.isEmpty)
        crashed.begin(.recent)
        crashed.begin(.settings)
        crashed.end(.recent)
        #expect(CrashBreadcrumb(url: url).unfinished == [.settings])
        #expect(CrashBreadcrumb(url: url).unfinished.isEmpty)
    }

    @Test func aDamagedFileIsIgnored() throws {
        defer { try? FileManager.default.removeItem(at: url) }
        try Data("not json".utf8).write(to: url)
        #expect(CrashBreadcrumb(url: url).unfinished.isEmpty)
    }

    @Test func aStoppedSyncLeavesNothingBehind() async throws {
        defer { try? FileManager.default.removeItem(at: url) }
        let fixture = try SyncFixture()
        let engine = SyncEngine(
            store: fixture.store, device: fixture.server, source: FailingSource(url: url), states: fixture.states,
            now: { FakeSyncServer.now }, breadcrumb: CrashBreadcrumb(url: url), phoneKeys: fixture.phoneKeys, wait: { _ in })
        #expect(await fixture.stop { _ = try await engine.run() } == .healthLocked)
        #expect(CrashBreadcrumb(url: url).unfinished.isEmpty)
    }
}

/// Fails the first read, after checking that the file names the running step.
private struct FailingSource: HealthChangeSource {
    let url: URL
    let types = ["HKQuantityTypeIdentifierHeartRate"]

    func changes(
        of type: String, in window: SampleWindow, after anchor: Data?, limit: Int
    ) async throws -> HealthChanges {
        let names = try JSONDecoder().decode([String].self, from: Data(contentsOf: url))
        #expect(names == [CrashPhase.recent.rawValue])
        throw SyncStop.healthLocked
    }

    func retrySeries(of type: String, uuid: UUID) async throws -> SeriesRetry {
        .gone
    }
}
