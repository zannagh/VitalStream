import HealthKit
import Testing
@testable import VitalStreamKit

struct HealthAuthorizationTests {
    /// Build 6 crashed here: the settings screen asked about each type alone.
    @Test func theSettingsSummaryKeepsHealthKitsRules() async {
        let store = ParentRuleStore()
        let inventory = HealthKitInventory(store: HKHealthStore(), authorization: .init(authorizing: store))
        let groups = await HealthGroupSummary.make(
            types: HealthTypeCatalog.names(optedIn: ["routes"]), inventory: inventory)
        #expect(store.violations.isEmpty)
        #expect(groups.allSatisfy { $0.state == .asked })
    }

    @Test(arguments: [[], ["routes"]] as [Set<String>])
    func theRequestSheetKeepsHealthKitsRules(optedIn: Set<String>) async throws {
        let store = ParentRuleStore()
        try await HealthAuthorization(authorizing: store)
            .requestRead(Set(HealthTypeCatalog.requestable(optedIn: optedIn)))
        #expect(store.requested.contains("HKWorkoutRouteTypeIdentifier") == optedIn.contains("routes"))
    }

    @Test func eachTypeAloneCanBeRequested() async throws {
        let store = ParentRuleStore()
        for type in HealthTypeCatalog.readable.values {
            try await HealthAuthorization(authorizing: store).requestRead([type])
            try await HealthAuthorization(authorizing: store).requestShare([type])
        }
        #expect(store.violations.isEmpty)
    }

    @Test func nothingIsAddedToAWriteRequest() {
        for name in VS1TypeGroups.types where WritableTypes.entry(for: name) != nil {
            if let type = HealthTypeCatalog.sampleType(named: name) {
                #expect(HealthAuthorization.acceptable([type]) == [type])
            }
        }
    }

    @Test func anUnknownTypeHasAnUnknownStatus() async {
        let store = ParentRuleStore()
        let inventory = HealthKitInventory(store: HKHealthStore(), authorization: .init(authorizing: store))
        #expect(HealthTypeCatalog.sampleType(named: "HKQuantityTypeIdentifierNotInThisSystem") == nil)
        #expect(await inventory.requestStatus(of: "HKQuantityTypeIdentifierNotInThisSystem") == .unknown)
        #expect(store.violations.isEmpty)
    }
}
