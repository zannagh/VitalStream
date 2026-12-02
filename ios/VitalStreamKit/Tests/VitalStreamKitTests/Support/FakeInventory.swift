import Foundation
@testable import VitalStreamKit

/// A health store for the diagnostics screen: counts and date ranges per type, made up.
final class FakeInventory: HealthInventory {
    let counts: [String: Int]
    let asked: Set<String>
    private let probed = Locked<[String]>([])

    /// Types whose dates were read.
    var probes: [String] {
        probed.withLock { $0 }
    }

    init(counts: [String: Int], asked: Set<String> = []) {
        self.counts = counts
        self.asked = asked
    }

    /// Types whose count times out.
    let failing = Locked<Set<String>>([])
    /// Types whose count reports what it saw and then does not answer.
    let hanging = Locked<Set<String>>([])
    /// While set, reading dates does not answer.
    let holdsDates = Locked(false)

    func requestStatus(of type: String) async -> HealthRequestStatus {
        asked.contains(type) ? .asked : .notAsked
    }

    func dateRange(of type: String) async throws -> ClosedRange<Date>? {
        probed.withLock { $0.append(type) }
        while holdsDates.withLock({ $0 }) {
            await Task.yield()
        }
        return (counts[type] ?? 0) > 0 ? Date(timeIntervalSince1970: 0)...Date(timeIntervalSince1970: 100) : nil
    }

    func count(of type: String, soFar: @escaping @Sendable (Int) -> Void) async throws -> Int {
        if failing.withLock({ $0.contains(type) }) {
            throw SyncStop.healthTimedOut
        }
        if hanging.withLock({ $0.contains(type) }) {
            soFar(counts[type] ?? 0)
            try await Task.sleep(for: .seconds(600))
        }
        return counts[type] ?? 0
    }
}
