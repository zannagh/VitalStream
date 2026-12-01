import Foundation
@testable import VitalStreamKit

/// A health store for the diagnostics screen: counts and date ranges per type, made up.
final class FakeInventory: HealthInventory {
    let counts: [String: Int]
    let asked: Set<String>
    private let requested = Locked<[[String]]>([])

    var accessRequests: [[String]] {
        requested.withLock { $0 }
    }

    init(counts: [String: Int], asked: Set<String> = []) {
        self.counts = counts
        self.asked = asked
    }

    func requestStatus(of type: String) async -> HealthRequestStatus {
        asked.contains(type) ? .asked : .notAsked
    }

    func dateRange(of type: String) async throws -> ClosedRange<Date>? {
        (counts[type] ?? 0) > 0 ? Date(timeIntervalSince1970: 0)...Date(timeIntervalSince1970: 100) : nil
    }

    func count(of type: String) async throws -> Int {
        counts[type] ?? 0
    }

    func requestReadAccess(to types: [String]) async throws {
        requested.withLock { $0.append(types) }
    }
}
