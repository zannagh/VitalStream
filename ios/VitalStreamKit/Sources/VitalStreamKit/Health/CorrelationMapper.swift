import HealthKit

/// The member samples of a correlation, as they go into its payload.
enum CorrelationMapper {
    /// Food can hold one sample per nutrient; the map lists 41 types, so this keeps one record well under the size
    /// limit while holding every nutrient HealthKit offers for a single food.
    static let memberLimit = 48

    /// The members in the order of their type names (then ids), so a correlation seals to the same bytes however
    /// HealthKit orders its set, and `omitted` counts those cut off by `limit`.
    static func members(of correlation: HKCorrelation, limit: Int) -> (members: [CorrelationMember], omitted: Int) {
        let all = correlation.objects.compactMap(member).sorted {
            ($0.type, $0.uuid.uuidString) < ($1.type, $1.uuid.uuidString)
        }
        return (Array(all.prefix(limit)), max(0, all.count - limit))
    }

    private static func member(_ object: HKSample) -> CorrelationMember? {
        let type = object.sampleType.identifier
        switch object {
        case let quantity as HKQuantitySample:
            if let converted = HealthUnits.value(of: quantity.quantity) {
                return CorrelationMember(uuid: quantity.uuid, type: type, value: converted.value, unit: converted.unit)
            }
            return CorrelationMember(uuid: quantity.uuid, type: type, quantityText: quantity.quantity.description)
        case let category as HKCategorySample:
            return CorrelationMember(uuid: category.uuid, type: type, value: Double(category.value))
        default:
            return nil
        }
    }
}
