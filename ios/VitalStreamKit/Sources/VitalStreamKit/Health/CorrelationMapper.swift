import HealthKit

/// The member samples of a correlation, as they go into its payload.
enum CorrelationMapper {
    /// Food can hold one sample per nutrient; the map lists 41 types, so this keeps one record well under the size
    /// limit while holding every nutrient HealthKit offers for a single food.
    static let memberLimit = 48

    /// The members of the correlation's own group (blood pressure's readings, food's nutrients), in the order of their
    /// type names (then ids), so a correlation seals to the same bytes however HealthKit orders its set; `omitted` counts
    /// those cut off by `limit`. A sample of another group stays out: it would travel under the wrong group's key.
    static func members(
        of correlation: HKCorrelation, in group: String?, limit: Int
    ) -> (members: [CorrelationMember], omitted: Int) {
        let all = keep(correlation.objects.compactMap(member), in: group).sorted {
            ($0.type, $0.uuid.uuidString) < ($1.type, $1.uuid.uuidString)
        }
        return (Array(all.prefix(limit)), max(0, all.count - limit))
    }

    /// The members whose type is in `group`.
    static func keep(_ members: [CorrelationMember], in group: String?) -> [CorrelationMember] {
        members.filter { VS1TypeGroups.group(of: $0.type) == group && group != nil }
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
