import HealthKit

/// The health store's contents, counted on the phone for the diagnostics screen.
public struct HealthKitInventory: HealthInventory {
    static let countPage = 10_000

    private let store: HKHealthStore
    private let authorization: HealthAuthorization

    public init(store: HKHealthStore) {
        self.init(store: store, authorization: HealthAuthorization(store: store))
    }

    init(store: HKHealthStore, authorization: HealthAuthorization) {
        self.store = store
        self.authorization = authorization
    }

    public func requestStatus(of type: String) async -> HealthRequestStatus {
        let members = HealthTypeCatalog.members(of: type)
        if !members.isEmpty {
            var statuses: [HealthRequestStatus] = []
            for member in members {
                statuses.append(await requestStatus(of: member))
            }
            return Self.combined(statuses)
        }
        guard let sampleType = HealthTypeCatalog.sampleType(named: type) else {
            return .unknown
        }
        return await authorization.requestStatus(read: [sampleType])
    }

    /// A correlation counts as asked once all its members are; one not asked yet makes it not asked.
    static func combined(_ members: [HealthRequestStatus]) -> HealthRequestStatus {
        if members.contains(.unknown) {
            return .unknown
        }
        return members.allSatisfy { $0 == .asked } ? .asked : .notAsked
    }

    public func dateRange(of type: String) async throws -> ClosedRange<Date>? {
        guard let first = try await edge(of: type, order: .forward),
              let last = try await edge(of: type, order: .reverse)
        else {
            return nil
        }
        return first...max(first, last)
    }

    public func count(of type: String, soFar: @escaping @Sendable (Int) -> Void) async throws -> Int {
        guard let sampleType = HealthTypeCatalog.sampleType(named: type) else {
            return 0
        }
        var anchor: HKQueryAnchor?
        var total = 0
        while true {
            let page = try await AnchoredPage.read(
                sampleType, after: anchor, limit: Self.countPage, within: HealthLimits.inventory, from: store)
            total += page.added.count
            soFar(total)
            anchor = page.anchor
            if page.added.count < Self.countPage {
                return total
            }
        }
    }

    private func edge(of type: String, order: SortOrder) async throws -> Date? {
        guard let sampleType = HealthTypeCatalog.sampleType(named: type) else {
            return nil
        }
        let query = HKSampleQueryDescriptor(
            predicates: [.sample(type: sampleType)], sortDescriptors: [SortDescriptor(\.startDate, order: order)],
            limit: 1)
        return try await Deadline.run(
            within: HealthLimits.inventory, error: SyncStop.healthTimedOut
        ) { [store] in try await query.result(for: store).first?.startDate }
    }
}
