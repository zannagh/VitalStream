import Foundation
import Testing
@testable import VitalStreamKit

/// The engine keeps, in memory only, what it sent of each type and the last error.
struct SyncProgressTests {
    private static let heart = "HKQuantityTypeIdentifierHeartRate"
    private static let steps = "HKQuantityTypeIdentifierStepCount"

    @Test func acknowledgedSamplesAndErrorsArePerType() async throws {
        let fixture = try SyncFixture()
        let source = FakeHealthSource([
            Self.heart: [([FakeHealthSource.sample()], [])],
            Self.steps: [([FakeHealthSource.sample(Self.steps), FakeHealthSource.sample(Self.steps)], [])],
        ])
        let engine = fixture.engine(source)
        _ = try await engine.run()
        #expect(engine.progress()[Self.steps]?.acknowledged == 2)
        #expect(engine.progress()[Self.heart]?.isCaughtUp == true)

        source.fail(Self.heart)
        #expect(await fixture.stop { _ = try await engine.run() } == .healthLocked)
        #expect(engine.progress()[Self.heart]?.lastError == SyncStop.healthLocked.explanation)
        #expect(engine.progress()[Self.steps]?.lastError == nil)
    }
}
