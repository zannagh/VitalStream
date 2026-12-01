import HealthKit

/// The health store's contents, counted on the phone for the diagnostics screen.
public struct HealthKitInventory: HealthInventory {
    static let countPage = 10_000

    private let store: HKHealthStore

    public init(store: HKHealthStore) {
        self.store = store
    }

    public func requestStatus(of type: String) async -> HealthRequestStatus {
        guard let sampleType = HealthTypeCatalog.sampleType(named: type),
              let status = try? await store.statusForAuthorizationRequest(toShare: [], read: [sampleType])
        else {
            return .unknown
        }
        switch status {
        case .shouldRequest: return .notAsked
        case .unnecessary: return .asked
        default: return .unknown
        }
    }

    public func dateRange(of type: String) async throws -> ClosedRange<Date>? {
        guard let first = try await edge(of: type, order: .forward),
              let last = try await edge(of: type, order: .reverse)
        else {
            return nil
        }
        return first...max(first, last)
    }

    public func count(of type: String) async throws -> Int {
        guard let sampleType = HealthTypeCatalog.sampleType(named: type) else {
            return 0
        }
        var anchor: HKQueryAnchor?
        var total = 0
        while true {
            let result = try await HKAnchoredObjectQueryDescriptor(
                predicates: [.sample(type: sampleType)], anchor: anchor, limit: Self.countPage
            ).result(for: store)
            total += result.addedSamples.count
            anchor = result.newAnchor
            if result.addedSamples.count < Self.countPage {
                return total
            }
        }
    }

    public func requestReadAccess(to types: [String]) async throws {
        let sampleTypes = Set(types.compactMap(HealthTypeCatalog.sampleType(named:)))
        guard HKHealthStore.isHealthDataAvailable(), !sampleTypes.isEmpty else {
            return
        }
        try await store.requestAuthorization(toShare: [], read: sampleTypes)
    }

    private func edge(of type: String, order: SortOrder) async throws -> Date? {
        guard let sampleType = HealthTypeCatalog.sampleType(named: type) else {
            return nil
        }
        let query = HKSampleQueryDescriptor(
            predicates: [.sample(type: sampleType)], sortDescriptors: [SortDescriptor(\.startDate, order: order)],
            limit: 1)
        return try await query.result(for: store).first?.startDate
    }
}
