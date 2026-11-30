import Foundation
import HealthKit
import Testing
@testable import VitalStreamKit

/// HealthKit types and unsaved objects only: no health store, so no permission is asked.
struct HealthTests {
    /// Fails when the map and the SDK drift apart.
    @Test func everyMapEntryIsReadableOrKnownNotToBe() {
        let unresolved = Set(VS1TypeGroups.types.filter { HealthTypeCatalog.sampleType(named: $0) == nil })
        #expect(unresolved == [
            "HKCorrelationTypeIdentifierBloodPressure", "HKCorrelationTypeIdentifierFood",
            "HKDataTypeIdentifierHeartbeatSeries", "HKWorkoutRouteTypeIdentifier",
        ])
        // The SDK's environmental audio exposure event has the older string, which is the one the map lists.
        #expect(HKCategoryTypeIdentifier.environmentalAudioExposureEvent.rawValue
            == "HKCategoryTypeIdentifierAudioExposureEvent")
        #expect(HKSeriesType.heartbeat().identifier == "HKDataTypeIdentifierHeartbeatSeries")
        #expect(HKSeriesType.workoutRoute().identifier == "HKWorkoutRouteTypeIdentifier")
        #expect(HKObjectType.workoutType().identifier == "HKWorkoutTypeIdentifier")
    }

    @Test func eachHealthKitTypeIsReadOnce() {
        let readable = HealthTypeCatalog.readable
        #expect(Set(readable.values.map(\.identifier)).count == readable.count)
        #expect(readable.keys.allSatisfy { VS1TypeGroups.group(of: $0) != nil })
    }

    @Test func quantitiesAreConvertedToAKnownUnit() {
        for symbol in HealthUnits.candidates {
            #expect(!HKUnit(from: symbol).unitString.isEmpty)
        }
        let rate = HKQuantity(unit: HKUnit(from: "count/min"), doubleValue: 60)
        #expect(HealthUnits.value(of: rate)?.unit == "count/min")
        let pressure = HKQuantity(unit: .millimeterOfMercury(), doubleValue: 1)
        #expect(HealthUnits.value(of: pressure)?.unit == "mmHg")
    }

    @Test func timesAreTruncatedToMicroseconds() {
        #expect(HealthSample.micros(Date(timeIntervalSince1970: 1.0000019)) == 1_000_001)
        #expect(HealthSampleMapper.text("synthetic") == "synthetic")
    }
}
