import HealthKit

/// The unit a quantity is uploaded in: the first of these that fits it.
enum HealthUnits {
    static let candidates = [
        "count", "m", "kg", "kcal", "s", "count/min", "degC", "mmHg", "mg/dL", "L", "W", "m/s", "IU", "S",
        "dBASPL", "ml/(kg*min)", "L/min", "kcal/(kg*hr)", "appleEffortScore",
    ]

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
