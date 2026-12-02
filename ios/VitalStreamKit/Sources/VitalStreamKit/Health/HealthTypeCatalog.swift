import HealthKit

/// The HealthKit types the app reads: the quantity, category and workout types of the VS1 map that this system knows.
/// Not read yet: correlations (HealthKit gives no read permission for them; their parts are quantity types in the map)
/// and series (heartbeat, workout route), whose contents need queries of their own.
public enum HealthTypeCatalog {
    private static let byName: [String: HKSampleType] = VS1TypeGroups.types.reduce(into: [:]) { result, name in
        result[name] = sampleType(named: name)
    }

    /// One name per HealthKit type: the map may list an older alias of the same type.
    public static let readable: [String: HKSampleType] = {
        var seen = Set<String>()
        return byName.sorted { $0.key < $1.key }.reduce(into: [:]) { result, entry in
            if seen.insert(entry.value.identifier).inserted {
                result[entry.key] = entry.value
            }
        }
    }()

    /// The HealthKit type of a type identifier, if this system knows it.
    public static func sampleType(named name: String) -> HKSampleType? {
        if name == HKObjectType.workoutType().identifier {
            return HKObjectType.workoutType()
        }
        if name.hasPrefix("HKQuantityTypeIdentifier") {
            return HKObjectType.quantityType(forIdentifier: HKQuantityTypeIdentifier(rawValue: name))
        }
        if name.hasPrefix("HKCategoryTypeIdentifier") {
            return HKObjectType.categoryType(forIdentifier: HKCategoryTypeIdentifier(rawValue: name))
        }
        return nil
    }
}
