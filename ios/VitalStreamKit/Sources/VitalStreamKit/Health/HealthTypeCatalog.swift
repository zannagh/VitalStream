import HealthKit

/// The HealthKit types the app reads: the quantity, category, workout and correlation types of the VS1 map that this
/// system knows. A correlation (blood pressure, food) is read like any type, but HealthKit gives no read permission for
/// it and raises when one is requested: its member samples are quantity types of the map, and a query returns the
/// correlations whose members the owner allowed. Not read yet: series (heartbeat, workout route), whose contents need
/// queries of their own.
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

    /// The types read access is requested for: every readable type but the correlations.
    public static let requestable: [HKSampleType] = readable.sorted { $0.key < $1.key }.map(\.value)
        .filter { !($0 is HKCorrelationType) }

    /// The types whose permission decides what a correlation holds: blood pressure's two readings, and food's
    /// nutrition quantities. Empty for every other type.
    public static func members(of name: String) -> [String] {
        switch name {
        case "HKCorrelationTypeIdentifierBloodPressure":
            ["HKQuantityTypeIdentifierBloodPressureSystolic", "HKQuantityTypeIdentifierBloodPressureDiastolic"]
        case "HKCorrelationTypeIdentifierFood":
            VS1TypeGroups.types.filter { VS1TypeGroups.group(of: $0) == "nutrition" && $0.hasPrefix("HKQuantity") }
        default:
            []
        }
    }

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
        if name.hasPrefix("HKCorrelationTypeIdentifier") {
            return HKObjectType.correlationType(forIdentifier: HKCorrelationTypeIdentifier(rawValue: name))
        }
        return nil
    }
}
