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
        of type: String, in window: SampleWindow, after anchor: Data?, limit: Int
    ) async throws -> HealthChanges {
        guard let sampleType = HealthTypeCatalog.readable[type], !HealthTypeCatalog.isOff(type, optedIn: optedIn()) else {
            return HealthChanges(added: [], deleted: [], anchor: anchor)
        }
        do {
            let result = try await AnchoredPage.read(
                sampleType, predicate: Self.predicate(for: window), after: anchor.flatMap(AnchorArchive.decode),
                limit: SeriesKind(type: type) == nil ? limit : min(limit, Self.seriesPageSize), from: store)
            SyncProgress.report()
            let page = try await records(of: result.added, as: type)
            return HealthChanges(
                added: page.added, deleted: Self.deletions(result.deleted.map(\.uuid), of: type),
                anchor: try AnchorArchive.encode(result.anchor), deferred: page.deferred, timedOut: page.gotNoAnswer)
        } catch let error as HKError where error.code == .errorDatabaseInaccessible {
            throw SyncStop.healthLocked
        } catch let error as HKError where error.code == .errorAuthorizationNotDetermined {
            // Not asked for yet: nothing to send, and the anchor stays.
            return HealthChanges(added: [], deleted: [], anchor: anchor)
        }
    }

    public func retrySeries(of type: String, uuid: UUID) async throws -> SeriesRetry {
        guard let kind = SeriesKind(type: type), let sampleType = HealthTypeCatalog.readable[type],
              !HealthTypeCatalog.isOff(type, optedIn: optedIn())
        else {
            return .gone
        }
        let query = HKSampleQueryDescriptor(
            predicates: [.sample(type: sampleType, predicate: HKQuery.predicateForObject(with: uuid))],
            sortDescriptors: [], limit: 1)
        do {
            let found = try await Deadline.run(
                within: HealthLimits.query, error: SyncStop.healthTimedOut
            ) { [store] in try await query.result(for: store) }
            guard let series = found.first as? HKSeriesSample else {
                return .gone
            }
            guard let points = try await points(of: series, kind: kind) else {
                return .incomplete
            }
            return .records(SeriesMapper.records(SeriesInfo(series), as: type, kind: kind, points: points))
        } catch let error as HKError where error.code == .errorDatabaseInaccessible {
            throw SyncStop.healthLocked
        }
    }

    /// The uuids to delete on the server. A series goes under its derived summary id; the server deletes the chunks that
    /// belong to it with it.
    static func deletions(_ uuids: [UUID], of type: String) -> [UUID] {
        SeriesKind(type: type) == nil ? uuids : uuids.map(SeriesIDs.summary(of:))
    }

    /// A series is its summary and chunks. Its points are read until HealthKit has given as many as it holds. A series
    /// Health still gives short after several reads, or does not answer for in time, is left out and returned as deferred (it is read again later, never
    /// uploaded partial, and never holds up the sync); a locked phone, a cancellation or any other failure ends the page
    /// and the sync, and the page is read again.
    private func records(of samples: [HKSample], as type: String) async throws -> SeriesPage {
        var page = SeriesPage()
        guard let kind = SeriesKind(type: type) else {
            page.add(samples.compactMap { HealthSampleMapper.map($0, as: type) })
            return page
        }
        for case let series as HKSeriesSample in samples {
            do {
                if let points = try await points(of: series, kind: kind) {
                    page.add(SeriesMapper.records(SeriesInfo(series), as: type, kind: kind, points: points))
                } else {
                    page.short(series.uuid)
                }
            } catch SyncStop.healthTimedOut {
                page.timedOut(series.uuid)
            } catch let error as HKError where error.code == .errorDatabaseInaccessible {
                throw SyncStop.healthLocked
            }
            SyncProgress.report()
        }
        return page
    }

    /// The points of a series, or nil when Health stays short of what it holds.
    private func points(of series: HKSeriesSample, kind: SeriesKind) async throws -> [[Double]]? {
        let reader = HealthKitSeriesReader(store: store)
        do {
            return try await SeriesLoader.load(count: series.count, cap: SeriesKind.cap(kind)) {
                try await Deadline.run(within: HealthLimits.series, error: SyncStop.healthTimedOut) {
                    try await reader.read(series)
                }
            }
        } catch SyncStop.healthIncomplete {
            return nil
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
