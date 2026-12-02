import HealthKit

/// Anchored object queries against the real health store.
public struct HealthKitChangeSource: HealthChangeSource {
    /// Series are read one query each, with their points held until sent, so a page of them is small.
    static let seriesPageSize = 10

    private let store: HKHealthStore
    private let optedIn: @Sendable () -> Set<String>

    /// `optedIn` names the opt-in groups (see `HealthTypeCatalog.optInGroups`) the owner turned on; read at every call.
    public init(store: HKHealthStore, optedIn: @escaping @Sendable () -> Set<String> = { [] }) {
        self.store = store
        self.optedIn = optedIn
    }

    public var types: [String] {
        HealthTypeCatalog.names(optedIn: optedIn())
    }

    public func changes(
        of type: String, in window: SampleWindow, after anchor: Data?, limit: Int, seriesKey: Data
    ) async throws -> HealthChanges {
        guard let sampleType = HealthTypeCatalog.readable[type], !HealthTypeCatalog.isOff(type, optedIn: optedIn()) else {
            return HealthChanges(added: [], deleted: [], anchor: anchor)
        }
        let descriptor = HKAnchoredObjectQueryDescriptor(
            predicates: [.sample(type: sampleType, predicate: Self.predicate(for: window))],
            anchor: anchor.flatMap(AnchorArchive.decode),
            limit: SeriesKind(type: type) == nil ? limit : min(limit, Self.seriesPageSize))
        do {
            let result = try await descriptor.result(for: store)
            return HealthChanges(
                added: try await records(of: result.addedSamples, as: type, ids: SeriesIDs(key: seriesKey)),
                deleted: Self.deletions(result.deletedObjects.map(\.uuid), of: type, ids: SeriesIDs(key: seriesKey)),
                anchor: try AnchorArchive.encode(result.newAnchor))
        } catch let error as HKError where error.code == .errorDatabaseInaccessible {
            throw SyncStop.healthLocked
        } catch let error as HKError where error.code == .errorAuthorizationNotDetermined {
            // Not asked for yet: nothing to send, and the anchor stays.
            return HealthChanges(added: [], deleted: [], anchor: anchor)
        }
    }

    /// The uuids to delete on the server. A series goes under its keyed summary id; the server deletes the chunks that
    /// belong to it with it.
    static func deletions(_ uuids: [UUID], of type: String, ids: SeriesIDs) -> [UUID] {
        SeriesKind(type: type) == nil ? uuids : uuids.map(ids.summary(of:))
    }

    /// A series is its summary and chunks. Its points are read until HealthKit has given as many as it holds; a failure
    /// (a locked phone, a cancellation, a short read) ends the page and the sync, and the page is read again later. A
    /// series is never uploaded without its points.
    private func records(of samples: [HKSample], as type: String, ids: SeriesIDs) async throws -> [HealthSample] {
        guard let kind = SeriesKind(type: type) else {
            return samples.compactMap { HealthSampleMapper.map($0, as: type) }
        }
        let reader = HealthKitSeriesReader(store: store)
        var records: [HealthSample] = []
        for case let series as HKSeriesSample in samples {
            let points: [[Double]]
            do {
                points = try await SeriesLoader.load(count: series.count, cap: SeriesKind.cap(kind)) {
                    try await reader.read(series)
                }
            } catch let error as HKError where error.code == .errorDatabaseInaccessible {
                throw SyncStop.healthLocked
            }
            records += SeriesMapper.records(SeriesInfo(series), as: type, kind: kind, points: points, ids: ids)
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
