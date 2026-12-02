import HealthKit

/// Anchored object queries against the real health store.
public struct HealthKitChangeSource: HealthChangeSource {
    /// Series are read one query each, with their points held until sent, so a page of them is small.
    static let seriesPageSize = 10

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
            limit: SeriesKind(type: type) == nil ? limit : min(limit, Self.seriesPageSize))
        do {
            let result = try await descriptor.result(for: store)
            return HealthChanges(
                added: try await records(of: result.addedSamples, as: type),
                deleted: Self.deletions(result.deletedObjects.map(\.uuid), of: type),
                anchor: try AnchorArchive.encode(result.newAnchor))
        } catch let error as HKError where error.code == .errorDatabaseInaccessible {
            throw SyncStop.healthLocked
        } catch let error as HKError where error.code == .errorAuthorizationNotDetermined {
            // Not asked for yet: nothing to send, and the anchor stays.
            return HealthChanges(added: [], deleted: [], anchor: anchor)
        }
    }

    /// The uuids to delete on the server: a series' too, with every chunk it may have had.
    static func deletions(_ uuids: [UUID], of type: String) -> [UUID] {
        guard SeriesKind(type: type) != nil else {
            return uuids
        }
        return uuids.flatMap { [$0] + SeriesChunkID.all(for: $0) }
    }

    /// A series is its summary and chunks. When its points cannot be read for another reason than a locked phone (which
    /// stops the sync, so the page is read again), the summary goes alone, marked incomplete, rather than the type
    /// blocking every later sync.
    private func records(of samples: [HKSample], as type: String) async throws -> [HealthSample] {
        guard let kind = SeriesKind(type: type) else {
            return samples.compactMap { HealthSampleMapper.map($0, as: type) }
        }
        let reader = HealthKitSeriesReader(store: store)
        var records: [HealthSample] = []
        for case let series as HKSeriesSample in samples {
            let points: [[Double]]?
            do {
                points = try await reader.points(of: series)
            } catch let error as HKError where error.code == .errorDatabaseInaccessible {
                throw SyncStop.healthLocked
            } catch {
                points = nil
            }
            records += SeriesMapper.records(SeriesInfo(series), as: type, kind: kind, points: points)
        }
        return records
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
