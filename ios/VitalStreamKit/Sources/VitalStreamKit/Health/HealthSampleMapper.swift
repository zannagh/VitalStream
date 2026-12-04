import HealthKit

/// A HealthKit sample as the app uploads it, under the map's name for the type that was queried.
enum HealthSampleMapper {
    static func map(
        _ sample: HKSample, as type: String, memberLimit: Int = CorrelationMapper.memberLimit
    ) -> HealthSample? {
        guard let payload = payload(of: sample, as: type, memberLimit: memberLimit) else {
            return nil
        }
        return HealthSample(
            uuid: sample.uuid,
            type: type,
            startMicros: HealthSample.micros(sample.startDate),
            endMicros: HealthSample.micros(sample.endDate),
            payload: payload)
    }

    private static func payload(of sample: HKSample, as type: String, memberLimit: Int) -> SamplePayload? {
        var payload: SamplePayload
        switch sample {
        case let quantity as HKQuantitySample:
            payload = SamplePayload(kind: .quantity)
            if let converted = HealthUnits.value(of: quantity.quantity) {
                (payload.value, payload.unit) = (converted.value, converted.unit)
            } else {
                payload.quantityText = quantity.quantity.description
            }
        case let category as HKCategorySample:
            payload = SamplePayload(kind: .category, value: Double(category.value))
        case let workout as HKWorkout:
            payload = SamplePayload(
                kind: .workout,
                workoutActivityType: workout.workoutActivityType.rawValue,
                durationSeconds: workout.duration)
        case let correlation as HKCorrelation:
            payload = SamplePayload(kind: .correlation)
            let (members, omitted) = CorrelationMapper.members(of: correlation, in: VS1TypeGroups.group(of: type), limit: memberLimit)
            payload.members = members
            payload.membersOmitted = omitted == 0 ? nil : omitted
        default:
            return nil
        }
        payload.sourceName = sample.sourceRevision.source.name
        payload.sourceBundleId = sample.sourceRevision.source.bundleIdentifier
        payload.metadata = sample.metadata.map(texts)
        return payload
    }

    /// Metadata as strings. A menstrual cycle start is always "1" or "0": how a boolean prints depends on how it
    /// reached the sample.
    private static func texts(_ metadata: [String: Any]) -> [String: String] {
        var texts = metadata.mapValues(text)
        if let starts = metadata[HKMetadataKeyMenstrualCycleStart] as? Bool {
            texts[HKMetadataKeyMenstrualCycleStart] = starts ? "1" : "0"
        }
        return texts
    }

    static func text(_ value: Any) -> String {
        switch value {
        case let date as Date: date.ISO8601Format()
        case let text as String: text
        default: String(describing: value)
        }
    }
}
