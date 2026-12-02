import HealthKit

/// Anchored object queries against the real health store.
public struct HealthKitChangeSource: HealthChangeSource {
    private let store: HKHealthStore

    public init(store: HKHealthStore) {
        self.store = store
    }

    public var types: [String] {
        HealthTypeCatalog.readable.keys.sorted()
    }

    public func changes(
        of type: String, in window: SampleWindow, after anchor: Data?, limit: Int
    ) async throws -> HealthChanges {
        guard let sampleType = HealthTypeCatalog.readable[type] else {
            return HealthChanges(added: [], deleted: [], anchor: anchor)
        }
        let descriptor = HKAnchoredObjectQueryDescriptor(
            predicates: [.sample(type: sampleType, predicate: Self.predicate(for: window))],
            anchor: anchor.flatMap(AnchorArchive.decode),
            limit: limit)
        do {
            let result = try await descriptor.result(for: store)
            return HealthChanges(
                added: result.addedSamples.compactMap { HealthSampleMapper.map($0, as: type) },
                deleted: result.deletedObjects.map(\.uuid),
                anchor: try AnchorArchive.encode(result.newAnchor))
        } catch let error as HKError where error.code == .errorDatabaseInaccessible {
            throw SyncStop.healthLocked
        } catch let error as HKError where error.code == .errorAuthorizationNotDetermined {
            // Not asked for yet: nothing to send, and the anchor stays.
            return HealthChanges(added: [], deleted: [], anchor: anchor)
        }
    }

    /// By start date, so the two windows split the samples without overlap.
    static func predicate(for window: SampleWindow) -> NSPredicate {
        switch window {
        case .startingFrom(let date):
            NSPredicate(format: "%K >= %@", HKPredicateKeyPathStartDate, date as NSDate)
        case .startingBefore(let date):
            NSPredicate(format: "%K < %@", HKPredicateKeyPathStartDate, date as NSDate)
        }
    }
}
