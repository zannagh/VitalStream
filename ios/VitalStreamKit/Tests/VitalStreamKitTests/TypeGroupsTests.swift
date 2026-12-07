import Foundation
import Testing
@testable import VitalStreamKit

/// The bundled type-group map must stay identical to the server's.
struct TypeGroupsTests {
    @Test func theBundledMapIsTheServersFile() throws {
        let server = try VectorFile.repositoryFile("src/VitalStream.Crypto/TypeGroups/vs1-type-groups.json")
        let bundled = try Data(contentsOf: try #require(VS1TypeGroups.bundledFile))
        #expect(bundled == server)
    }

    /// One summary type per group with quantity types, in that group; none is a HealthKit type the app would read.
    @Test func eachGroupWithQuantitiesHasOneSummaryType() {
        let quantityGroups = Set(VS1TypeGroups.types.filter { $0.hasPrefix("HKQuantityTypeIdentifier") }.compactMap(VS1TypeGroups.group(of:)))
        #expect(Set(HourlySummaryType.types.compactMap(VS1TypeGroups.group(of:))) == quantityGroups)
        #expect(HourlySummaryType.types.count == quantityGroups.count)
        #expect(HourlySummaryType.of(group: "vitals") == "VitalStreamSummaryVitals")
        #expect(HourlySummaryType.of(group: "routes") == nil)
        #expect(HealthTypeCatalog.unsupported(in: HourlySummaryType.types).isEmpty)
        #expect(HourlySummaryType.types.allSatisfy { HealthTypeCatalog.readable[$0] == nil })
    }

    private static let symptoms = [
        "AbdominalCramps", "Acne", "AppetiteChanges", "BladderIncontinence", "Bloating", "BreastPain",
        "ChestTightnessOrPain", "Chills", "Constipation", "Coughing", "Diarrhea", "Dizziness", "DrySkin", "Fainting",
        "Fatigue", "Fever", "GeneralizedBodyAche", "HairLoss", "Headache", "Heartburn", "HotFlashes", "LossOfSmell",
        "LossOfTaste", "LowerBackPain", "MemoryLapse", "MoodChanges", "Nausea", "NightSweats", "PelvicPain",
        "RapidPoundingOrFlutteringHeartbeat", "RunnyNose", "ShortnessOfBreath", "SinusCongestion", "SkippedHeartbeat",
        "SleepChanges", "SoreThroat", "VaginalDryness", "Vomiting", "Wheezing",
    ]

    @Test func symptomsAreRestrictedReadOnlyAndKnownToHealthKit() {
        for name in Self.symptoms.map({ "HKCategoryTypeIdentifier" + $0 }) {
            #expect(VS1TypeGroups.group(of: name) == "symptoms", Comment(rawValue: name))
            #expect(WriteTier.of(name) == .restricted, Comment(rawValue: name))
            #expect(WritableTypes.entry(for: name) == nil, Comment(rawValue: name))
            #expect(HealthTypeCatalog.sampleType(named: name) != nil, Comment(rawValue: name))
        }
    }

    @Test func routesAreTheirOwnBlockedGroup() {
        #expect(VS1TypeGroups.group(of: "HKWorkoutRouteTypeIdentifier") == "routes")
        #expect(VS1TypeGroups.group(of: "HKWorkoutTypeIdentifier") == "workouts")
        #expect(WriteTier.of("HKWorkoutRouteTypeIdentifier") == .blocked)
        #expect(VS1TypeGroups.groups.isSuperset(of: ["symptoms", "routes"]))
    }

    @Test func newQuantityAndEventTypesAreMappedReadOnlyAndKnownToHealthKit() {
        let expected = [
            "HKQuantityTypeIdentifierCrossCountrySkiingSpeed": "activity",
            "HKQuantityTypeIdentifierPaddleSportsSpeed": "activity",
            "HKQuantityTypeIdentifierRowingSpeed": "activity",
            "HKQuantityTypeIdentifierWorkoutEffortScore": "activity",
            "HKQuantityTypeIdentifierEstimatedWorkoutEffortScore": "activity",
            "HKCategoryTypeIdentifierHandwashingEvent": "activity",
            "HKCategoryTypeIdentifierToothbrushingEvent": "activity",
            "HKCategoryTypeIdentifierSleepApneaEvent": "sleep",
        ]
        for (name, group) in expected {
            #expect(VS1TypeGroups.group(of: name) == group, Comment(rawValue: name))
            #expect(WritableTypes.entry(for: name) == nil, Comment(rawValue: name))
            #expect(HealthTypeCatalog.readable[name] != nil, Comment(rawValue: name))
        }
    }

    @Test func noCandidateThatThisSystemKnowsIsLeftUnmapped() {
        #expect(HealthTypeCandidates.unmapped.isEmpty)
    }

    @Test func lookupsUseTheMap() {
        #expect(VS1TypeGroups.group(of: "HKQuantityTypeIdentifierHeartRate") == "vitals")
        #expect(VS1TypeGroups.group(of: "HKCategoryTypeIdentifierSleepAnalysis") == "sleep")
        #expect(VS1TypeGroups.group(of: "HKQuantityTypeIdentifierUnknown") == nil)
        #expect(VS1TypeGroups.groups.isSuperset(of: ["activity", "body", "vitals", "sleep"]))
    }
}
