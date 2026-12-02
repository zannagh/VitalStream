import Foundation
@testable import VitalStreamKit

/// Pages per type and window; the anchor is the number of the next page. `history` is read before the recent window's
/// start, `recent` from it on.
final class FakeHealthSource: HealthChangeSource {
    let types: [String]
    private let history: [String: [HealthChanges]]
    private let recent: [String: [HealthChanges]]
    private let log = Locked<[String]>([])
    private let failing = Locked<Set<String>>([])

    /// Each query as `type` (history) or `type@recent`.
    var queries: [String] {
        log.withLock { $0 }
    }

    var historyQueries: [String] {
        queries.filter { !$0.hasSuffix("@recent") }
    }

    init(
        _ pages: [String: [(added: [HealthSample], deleted: [UUID])]],
        recent: [String: [(added: [HealthSample], deleted: [UUID])]] = [:]
    ) {
        types = Set(pages.keys).union(recent.keys).sorted()
        history = pages.mapValues(Self.numbered)
        self.recent = recent.mapValues(Self.numbered)
    }

    /// Queries of `type` throw from now on.
    func fail(_ type: String) {
        _ = failing.withLock { $0.insert(type) }
    }

    func changes(
        of type: String, in window: SampleWindow, after anchor: Data?, limit: Int, seriesKey: Data
    ) async throws -> HealthChanges {
        let isRecent = if case .startingFrom = window { true } else { false }
        log.withLock { $0.append(isRecent ? type + "@recent" : type) }
        if failing.withLock({ $0.contains(type) }) {
            throw SyncStop.healthLocked
        }
        let index = Int(anchor?.first ?? 0)
        let list = (isRecent ? recent : history)[type] ?? []
        return index < list.count ? list[index] : HealthChanges(added: [], deleted: [], anchor: anchor ?? Data([0]))
    }

    private static func numbered(_ list: [(added: [HealthSample], deleted: [UUID])]) -> [HealthChanges] {
        list.enumerated().map { HealthChanges(added: $1.added, deleted: $1.deleted, anchor: Data([UInt8($0 + 1)])) }
    }

    static func sample(_ type: String = "HKQuantityTypeIdentifierHeartRate", padding: Int = 0) -> HealthSample {
        HealthSample(
            uuid: UUID(), type: type, startMicros: 1_000_001, endMicros: 2_000_002,
            payload: SamplePayload(
                kind: .quantity, value: 1, unit: "count", sourceBundleId: "test.source",
                metadata: padding == 0 ? nil : ["synthetic": String(repeating: "x", count: padding)]))
    }
}
