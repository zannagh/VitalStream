import HealthKit

/// The one place the app asks HealthKit for access, or whether it was asked. It only passes sets HealthKit accepts:
/// every series type comes with its parent type, correlations are left out, and an empty set is never passed.
public struct HealthAuthorization: Sendable {
    private let store: any HealthAuthorizing

    public init(store: HKHealthStore) {
        self.store = store
    }

    init(authorizing store: any HealthAuthorizing) {
        self.store = store
    }

    /// Whether Health would show its sheet for `types`; unknown when none of them can be asked for.
    public func requestStatus(read types: Set<HKSampleType>) async -> HealthRequestStatus {
        let types = Self.acceptable(types)
        guard !types.isEmpty,
              let status = try? await Deadline.run(
                  within: HealthLimits.requestStatus, error: SyncStop.healthTimedOut,
                  operation: { [store] in try await store.statusForAuthorizationRequest(toShare: [], read: types) })
        else {
            return .unknown
        }
        switch status {
        case .shouldRequest: return .notAsked
        case .unnecessary: return .asked
        default: return .unknown
        }
    }

    public func requestRead(_ types: Set<HKSampleType>) async throws {
        let types = Self.acceptable(types)
        if !types.isEmpty {
            try await store.requestAuthorization(toShare: [], read: types)
        }
    }

    public func requestShare(_ types: Set<HKSampleType>) async throws {
        let types = Self.acceptable(types)
        if !types.isEmpty {
            try await store.requestAuthorization(toShare: types, read: [])
        }
    }

    static func acceptable(_ types: Set<HKSampleType>) -> Set<HKSampleType> {
        let allowed = types.filter { !($0 is HKCorrelationType) }
        return allowed.union(allowed.compactMap(parent))
    }

    /// The type HealthKit wants in the same request.
    static func parent(of type: HKSampleType) -> HKSampleType? {
        switch type.identifier {
        case HKSeriesType.workoutRoute().identifier: HKObjectType.workoutType()
        case HKSeriesType.heartbeat().identifier: HKObjectType.quantityType(forIdentifier: .heartRateVariabilitySDNN)
        default: nil
        }
    }
}
