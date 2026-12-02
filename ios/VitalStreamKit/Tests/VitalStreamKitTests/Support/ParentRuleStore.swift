import Foundation
import HealthKit
@testable import VitalStreamKit

/// Enforces HealthKit's rules for authorization sets. Where HealthKit raises, it throws and notes a violation (which a
/// `try?` in the code under test cannot hide).
final class ParentRuleStore: HealthAuthorizing, @unchecked Sendable {
    struct Raised: Error {}

    private let lock = NSLock()
    private var violationList: [String] = []
    private var requestedSet: Set<String> = []

    var violations: [String] { lock.withLock { violationList } }
    var requested: Set<String> { lock.withLock { requestedSet } }

    func statusForAuthorizationRequest(
        toShare: Set<HKSampleType>, read: Set<HKObjectType>
    ) async throws -> HKAuthorizationRequestStatus {
        try check(toShare, read)
        return .unnecessary
    }

    func requestAuthorization(toShare: Set<HKSampleType>, read: Set<HKObjectType>) async throws {
        try check(toShare, read)
    }

    private func check(_ share: Set<HKSampleType>, _ read: Set<HKObjectType>) throws {
        let names = Set(share.map(\.identifier)).union(read.map(\.identifier))
        let parents = [
            "HKWorkoutRouteTypeIdentifier": "HKWorkoutTypeIdentifier",
            "HKDataTypeIdentifierHeartbeatSeries": "HKQuantityTypeIdentifierHeartRateVariabilitySDNN",
        ]
        var found = names.filter { name in parents[name].map { !names.contains($0) } ?? false }
        found.formUnion(names.filter { $0.hasPrefix("HKCorrelation") })
        if names.isEmpty {
            found.insert("empty")
        }
        try lock.withLock {
            requestedSet.formUnion(names)
            violationList += found
            if !found.isEmpty {
                throw Raised()
            }
        }
    }
}
