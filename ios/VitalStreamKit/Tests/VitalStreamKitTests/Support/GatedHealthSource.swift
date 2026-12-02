import Foundation
@testable import VitalStreamKit

/// A source whose reads never answer until the test answers them, in the order they were asked.
final class GatedHealthSource: HealthChangeSource {
    let types: [String]
    private let reads = Locked<[OneReply<HealthChanges>]>([])

    init(type: String) {
        types = [type]
    }

    func waitForReads(_ count: Int) async {
        while reads.withLock({ $0.count }) < count {
            await Task.yield()
        }
    }

    func answer(_ read: Int, with result: Result<HealthChanges, any Error>) {
        reads.withLock { $0[read] }.finish(result)
    }

    func changes(of type: String, in window: SampleWindow, after anchor: Data?, limit: Int) async throws -> HealthChanges {
        let reply = OneReply<HealthChanges>()
        reads.withLock { $0.append(reply) }
        return try await reply.value()
    }

    func retrySeries(of type: String, uuid: UUID) async throws -> SeriesRetry {
        .gone
    }
}
