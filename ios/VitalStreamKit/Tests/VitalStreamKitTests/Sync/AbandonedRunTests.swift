import Foundation
import Testing
@testable import VitalStreamKit

/// A run that was given up on wakes up while a newer one runs: it changes nothing the newer one shows.
struct AbandonedRunTests {
    private static let heartRate = "HKQuantityTypeIdentifierHeartRate"
    private let url = URL.temporaryDirectory.appending(path: "vs-abandoned-\(UUID().uuidString).json")

    private func notes() throws -> [String] {
        try JSONDecoder().decode([String].self, from: Data(contentsOf: url))
    }

    @Test(.timeLimit(.minutes(1)), arguments: [true, false])
    func itLeavesTheNewRunsStepProgressAndNotesAlone(fails: Bool) async throws {
        defer { try? FileManager.default.removeItem(at: url) }
        let fixture = try SyncFixture()
        let source = GatedHealthSource(type: Self.heartRate)
        let engine = SyncEngine(
            store: fixture.store, device: fixture.server, source: source, states: fixture.states,
            now: { FakeSyncServer.now }, breadcrumb: CrashBreadcrumb(url: url), phoneKeys: fixture.phoneKeys, wait: { _ in })
        let old = Task { try await engine.run() }
        await source.waitForReads(1)
        let new = Task { try await engine.run() }
        await source.waitForReads(2)
        // Only the new run's note is left.
        #expect(try notes() == [CrashPhase.recent.rawValue])
        let progress = engine.activity.progress

        let page = HealthChanges(added: [FakeHealthSource.sample(Self.heartRate)], deleted: [], anchor: Data([1]))
        source.answer(0, with: fails ? .failure(SyncStop.healthLocked) : .success(page))
        await #expect(throws: (any Error).self) { try await old.value }

        #expect(engine.activity.progress == progress)
        #expect(engine.activity.phase == .recent)
        #expect(try notes() == [CrashPhase.recent.rawValue])
        #expect(engine.progress().isEmpty && engine.lastSeen().isEmpty)
        #expect(fixture.server.batches.isEmpty)

        let empty = HealthChanges(added: [], deleted: [], anchor: Data([1]))
        source.answer(1, with: .success(empty))
        await source.waitForReads(3)
        source.answer(2, with: .success(empty))
        _ = try await new.value
        #expect(try notes().isEmpty && engine.activity.phase == nil)
    }
}
