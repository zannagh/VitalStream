import HealthKit
import VitalStreamKit

/// Read authorization, observer queries and background delivery. The app never writes to HealthKit here. Correlations
/// (blood pressure, food) are left out of all three, since HealthKit raises when asked for them: their members are
/// asked for and observed, and a sync that those trigger reads the correlations too. Series (heartbeat, workout route)
/// are asked for but not observed; the syncs of other types read them.
@MainActor
final class HealthAccess {
    private let store: HKHealthStore
    private var queries: [HKQuery] = []

    init(store: HKHealthStore) {
        self.store = store
    }

    func requestReadAccess() async throws {
        guard HKHealthStore.isHealthDataAvailable() else {
            throw HKError(.errorHealthDataUnavailable)
        }
        try await HealthAuthorization(store: store)
            .requestRead(Set(HealthTypeCatalog.requestable(optedIn: ContextSettings.healthOptIns)))
    }

    /// Replaces the observers; one started before authorization only ever reports an error.
    func observe(_ coordinator: SyncCoordinator) {
        guard HKHealthStore.isHealthDataAvailable() else {
            return
        }
        queries.forEach(store.stop)
        queries = HealthTypeCatalog.observable.map { Self.observer(of: $0, coordinator: coordinator) }
        queries.forEach(store.execute)
    }

    /// Ends the observers and the system's wake-ups for them.
    func stop() async {
        queries.forEach(store.stop)
        queries = []
        try? await store.disableAllBackgroundDelivery()
    }

    func enableBackgroundDelivery() async {
        for type in HealthTypeCatalog.observable {
            // A type the system refuses is still synced by the other triggers. Some are delivered hourly at most.
            try? await store.enableBackgroundDelivery(for: type, frequency: .immediate)
        }
    }

    /// Not isolated: HealthKit calls the handler on its own queue. The completion is always called, since HealthKit
    /// stops delivering after three missed ones.
    private nonisolated static func observer(of type: HKSampleType, coordinator: SyncCoordinator) -> HKObserverQuery {
        HKObserverQuery(sampleType: type, predicate: nil) { _, completion, error in
            let done = ObserverCompletion(completion)
            let failed = error != nil
            Task { @MainActor in
                if !failed {
                    // iOS gives about 30 seconds. The sync itself goes on after this limit; only the answer to HealthKit
                    // does not wait for it.
                    await Deadline.atMost(.seconds(25)) {
                        await coordinator.sync()
                    }
                }
                done.call()
            }
        }
    }
}
