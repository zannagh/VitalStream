import Foundation
@testable import VitalStreamKit

/// Pages per type and window; the anchor is the number of the next page. `history` is read before the recent window's
/// start, `recent` from it on.
final class FakeHealthSource: HealthChangeSource {
    let types: [String]
    private let history: [String: [HealthChanges]]
    private let recent: [String: [HealthChanges]]
    private let log = Locked<[String]>([])
    /// Types whose first history page gets no answer for any of its series.
    let silent = Locked<Set<String>>([])
    private let failing = Locked<[String: SyncStop]>([:])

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
    func fail(_ type: String, with stop: SyncStop = .healthLocked) {
        failing.withLock { $0[type] = stop }
    }

    /// Series (by type) that the first history page names as deferred.
    let deferring = Locked<[String: [UUID]]>([:])
    /// What `retrySeries` answers, in order, per series; `.gone` when it runs out.
    let retryAnswers = Locked<[UUID: [SeriesRetry]]>([:])
    let retryCalls = Locked<[UUID]>([])

    func retrySeries(of type: String, uuid: UUID) async throws -> SeriesRetry {
        retryCalls.withLock { $0.append(uuid) }
        return retryAnswers.withLock { answers in
            guard var list = answers[uuid], !list.isEmpty else {
                return .gone
            }
            let next = list.removeFirst()
            answers[uuid] = list
            return next
        }
    }

    func changes(of type: String, in window: SampleWindow, after anchor: Data?, limit: Int) async throws -> HealthChanges {
        let isRecent = if case .startingFrom = window { true } else { false }
        log.withLock { $0.append(isRecent ? type + "@recent" : type) }
        if let stop = failing.withLock({ $0[type] }) {
            throw stop
        }
        let index = Int(anchor?.first ?? 0)
        let list = (isRecent ? recent : history)[type] ?? []
        guard index < list.count else {
            return HealthChanges(added: [], deleted: [], anchor: anchor ?? Data([0]))
        }
        let page = list[index]
        let deferred = index == 0 && !isRecent ? deferring.withLock { $0[type] ?? [] } : []
        return HealthChanges(
            added: page.added, deleted: page.deleted, anchor: page.anchor, deferred: deferred,
            timedOut: index == 0 && !isRecent && silent.withLock { $0.contains(type) })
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
