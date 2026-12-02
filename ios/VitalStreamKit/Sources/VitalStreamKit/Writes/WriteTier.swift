/// How much care a type needs before the phone writes it. The phone's own table, not the server's, decides.
public enum WriteTier: Int, Comparable, Sendable {
    /// Never written: insulin delivery, medication and dose events.
    case blocked = 0
    case standard = 1
    /// Glucose, blood pressure, carbohydrates, alcohol and the reproductive group: every write is confirmed.
    case restricted = 2

    public static func < (lhs: WriteTier, rhs: WriteTier) -> Bool {
        lhs.rawValue < rhs.rawValue
    }

    private static let blockedTypes: Set<String> = [
        "HKQuantityTypeIdentifierInsulinDelivery",
        "HKMedicationDoseEventTypeIdentifierMedicationDoseEvent",
        "HKClinicalTypeIdentifierMedicationRecord",
    ]

    private static let restrictedTypes: Set<String> = [
        "HKQuantityTypeIdentifierBloodGlucose",
        "HKQuantityTypeIdentifierBloodPressureSystolic",
        "HKQuantityTypeIdentifierBloodPressureDiastolic",
        "HKCorrelationTypeIdentifierBloodPressure",
        "HKQuantityTypeIdentifierDietaryCarbohydrates",
        "HKQuantityTypeIdentifierBloodAlcoholContent",
        "HKQuantityTypeIdentifierNumberOfAlcoholicBeverages",
    ]

    /// The tier of `type`; every type not known to be blocked or restricted is standard (the allow-list then decides
    /// whether it may be written at all).
    public static func of(_ type: String) -> WriteTier {
        if blockedTypes.contains(type) {
            return .blocked
        }
        if restrictedTypes.contains(type) || VS1TypeGroups.group(of: type) == "reproductive" {
            return .restricted
        }
        return .standard
    }

    /// The wire name of a signed tier (`standard` or `restricted`).
    init?(wire: String) {
        switch wire {
        case "standard": self = .standard
        case "restricted": self = .restricted
        default: return nil
        }
    }
}
