import Foundation
@testable import VitalStreamKit

/// Pages per type; the anchor is the number of the next page.
final class FakeHealthSource: HealthChangeSource {
    let types: [String]
    private let pages: [String: [HealthChanges]]
    private let log = Locked<[String]>([])

    var queries: [String] {
        log.withLock { $0 }
    }

    init(_ pages: [String: [(added: [HealthSample], deleted: [UUID])]]) {
        types = pages.keys.sorted()
        self.pages = pages.mapValues { list in
            list.enumerated().map { HealthChanges(added: $1.added, deleted: $1.deleted, anchor: Data([UInt8($0 + 1)])) }
        }
    }

    func changes(of type: String, after anchor: Data?, limit: Int) async throws -> HealthChanges {
        log.withLock { $0.append(type) }
        let index = Int(anchor?.first ?? 0)
        let list = pages[type] ?? []
        return index < list.count ? list[index] : HealthChanges(added: [], deleted: [], anchor: anchor)
    }

    static func sample(_ type: String = "HKQuantityTypeIdentifierHeartRate", padding: Int = 0) -> HealthSample {
        HealthSample(
            uuid: UUID(), type: type, startMicros: 1_000_001, endMicros: 2_000_002,
            payload: SamplePayload(
                kind: .quantity, value: 1, unit: "count", sourceBundleId: "test.source",
                metadata: padding == 0 ? nil : ["synthetic": String(repeating: "x", count: padding)]))
    }
}
