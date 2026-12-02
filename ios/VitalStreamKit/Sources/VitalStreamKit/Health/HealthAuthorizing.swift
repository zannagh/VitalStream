import HealthKit

/// HealthKit's two authorization calls. Both raise an Objective-C exception, which Swift cannot catch, for a set of
/// types they do not accept. Only `HealthAuthorization` calls them.
protocol HealthAuthorizing: Sendable {
    func statusForAuthorizationRequest(
        toShare: Set<HKSampleType>, read: Set<HKObjectType>
    ) async throws -> HKAuthorizationRequestStatus
    func requestAuthorization(toShare: Set<HKSampleType>, read: Set<HKObjectType>) async throws
}

extension HKHealthStore: HealthAuthorizing {}
