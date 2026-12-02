/// HealthKit sample types that the VS1 type-group map does not list, as far as this app knows them. The diagnostics
/// screen checks those the app already has read access to for data, so a type worth adding to the map shows up; it
/// never asks for access to them. Only identifiers this system knows are used. Every quantity and category type the
/// app knew of is mapped now; what stays is a name HealthKit does not use on every system, kept so a later addition to
/// the list has a place.
public enum HealthTypeCandidates {
    static let names: [String] = quantities.map { "HKQuantityTypeIdentifier" + $0 }
        + categories.map { "HKCategoryTypeIdentifier" + $0 }

    private static let quantities: [String] = []

    private static let categories = ["EnvironmentalAudioExposureEvent"]

    /// The candidates this system knows and the map does not list.
    public static var unmapped: [String] {
        names.filter { VS1TypeGroups.group(of: $0) == nil && HealthTypeCatalog.sampleType(named: $0) != nil }.sorted()
    }
}
