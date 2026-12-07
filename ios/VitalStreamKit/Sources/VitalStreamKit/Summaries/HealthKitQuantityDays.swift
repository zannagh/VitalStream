import HealthKit

/// A quantity type's values that start in a range, read from Health for the hourly summaries, each in the unit its raw
/// sample carries (`HealthUnits`). A value in a unit the app does not know is left out, as it has no number there.
public struct HealthKitQuantityDays: QuantityDayReading {
    private let store: HKHealthStore

    public init(store: HKHealthStore) {
        self.store = store
    }

    public func values(of type: String, fromMicros: Int64, beforeMicros: Int64) async throws -> [QuantityValue] {
        guard let quantityType = HealthTypeCatalog.sampleType(named: type) as? HKQuantityType else {
            return []
        }
        let (from, before) = (Date(timeIntervalSince1970: Double(fromMicros) / 1e6), Date(timeIntervalSince1970: Double(beforeMicros) / 1e6))
        let query = HKSampleQueryDescriptor(
            predicates: [.quantitySample(type: quantityType, predicate: HKQuery.predicateForSamples(withStart: from, end: before, options: .strictStartDate))],
            sortDescriptors: [], limit: nil)
        let samples = try await Deadline.run(within: HealthLimits.query, error: SyncStop.healthTimedOut) { [store] in
            try await query.result(for: store)
        }
        return samples.compactMap { sample in
            HealthUnits.value(of: sample.quantity).map {
                QuantityValue(startMicros: HealthSample.micros(sample.startDate), value: $0.value, unit: $0.unit)
            }
        }
    }
}
