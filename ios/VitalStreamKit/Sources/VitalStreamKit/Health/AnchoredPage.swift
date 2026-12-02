import HealthKit

/// One page of an anchored query. The query is stopped when it does not answer in time or the reader is cancelled.
struct AnchoredPage: Sendable {
    let added: [HKSample]
    let deleted: [HKDeletedObject]
    let anchor: HKQueryAnchor

    static func read(
        _ type: HKSampleType, predicate: NSPredicate? = nil, after anchor: HKQueryAnchor?, limit: Int,
        within time: Duration = HealthLimits.query, from store: HKHealthStore
    ) async throws -> AnchoredPage {
        try await Deadline.run(within: time, error: SyncStop.healthTimedOut, start: { reply in
            let query = HKAnchoredObjectQuery(
                type: type, predicate: predicate, anchor: anchor, limit: limit
            ) { @Sendable _, added, deleted, next, error in
                guard let next, error == nil else {
                    reply.finish(.failure(error ?? HKError(.unknownError)))
                    return
                }
                reply.finish(.success(AnchoredPage(added: added ?? [], deleted: deleted ?? [], anchor: next)))
            }
            store.execute(query)
            return { store.stop(query) }
        })
    }
}
