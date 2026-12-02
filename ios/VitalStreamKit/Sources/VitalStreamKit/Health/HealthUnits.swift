import HealthKit

/// The unit a quantity is uploaded in: the first of these that fits it.
public enum HealthUnits {
    static let candidates: [String] = {
        if #available(iOS 18, macOS 15, *) {
            return symbols(knowsEffort: true)
        }
        return symbols(knowsEffort: false)
    }()

    private static let common = [
        "count", "m", "kg", "kcal", "s", "count/min", "degC", "mmHg", "mg/dL", "L", "W", "m/s", "IU", "S",
        "dBASPL", "ml/(kg*min)", "L/min", "kcal/(kg*hr)",
    ]

    /// `HKUnit(from:)` raises for a unit the system does not know; the effort score came with iOS 18.
    static func symbols(knowsEffort: Bool) -> [String] {
        knowsEffort ? common + ["appleEffortScore"] : common
    }

    /// The unit, if `type` takes it: HealthKit raises for a sample in any other. `symbol` is one of the allow-list's.
    public static func unit(_ symbol: String, for type: HKQuantityType) -> HKUnit? {
        let unit = HKUnit(from: symbol)
        return type.is(compatibleWith: unit) ? unit : nil
    }

    static func value(of quantity: HKQuantity) -> (value: Double, unit: String)? {
        for symbol in candidates {
            let unit = HKUnit(from: symbol)
            if quantity.is(compatibleWith: unit) {
                return (quantity.doubleValue(for: unit), symbol)
            }
        }
        return nil
    }
}
