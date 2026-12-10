import HealthKit
import OSLog
import VitalStreamKit

/// Read authorization, observer queries and background delivery. The app never writes to HealthKit here. Correlations
/// (blood pressure, food) are left out of all three, since HealthKit raises when asked for them: their members are
/// asked for and observed, and a sync that those trigger reads the correlations too. Series (heartbeat, workout route)
/// are asked for but not observed; the syncs of other types read them.
@MainActor
final class HealthAccess {
    private static let logger = Logger(subsystem: "me.zannagh.vitalstream", category: "background-delivery")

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
    func observe(_ wakes: SyncWakes) {
        guard HKHealthStore.isHealthDataAvailable() else {
            return
        }
        queries.forEach(store.stop)
        queries = HealthTypeCatalog.observable.map { Self.observer(of: $0, wakes: wakes) }
        queries.forEach(store.execute)
    }

    /// Ends the observers and the system's wake-ups for them.
    func stop() async {
        queries.forEach(store.stop)
        queries = []
        try? await store.disableAllBackgroundDelivery()
    }

    /// Asks for wakes on every observed type; asking again for one already on changes nothing, so this runs at every
    /// launch. Returns the identifiers of the types the system refused: those are still synced by the other triggers.
    /// Some types are delivered hourly at most.
    func enableBackgroundDelivery() async -> [String] {
        guard HKHealthStore.isHealthDataAvailable() else {
            return []
        }
        var refused: [String] = []
        for type in HealthTypeCatalog.observable {
            do {
                try await store.enableBackgroundDelivery(for: type, frequency: .immediate)
            } catch {
                let code = (error as? HKError)?.code.rawValue ?? -1
                Self.logger.error("Background delivery refused for \(type.identifier, privacy: .public): HKError \(code)")
                refused.append(type.identifier)
            }
        }
        return refused
    }

    /// Not isolated: HealthKit calls the handler on its own queue. The completion is called when the wake's recent-only
    /// pass ends, and always before iOS's limit of about 30 seconds, since HealthKit stops delivering after three missed
    /// ones. A pass still running then goes on in the time the wake holds, until that runs out.
    private nonisolated static func observer(of type: HKSampleType, wakes: SyncWakes) -> HKObserverQuery {
        HKObserverQuery(sampleType: type, predicate: nil) { _, completion, error in
            let done = ObserverCompletion(completion)
            let failed = error != nil
            Task { @MainActor in
                if !failed {
                    await Deadline.atMost(.seconds(25)) {
                        await wakes.wake(.observer)
                    }
                }
                done.call()
            }
        }
    }
}
