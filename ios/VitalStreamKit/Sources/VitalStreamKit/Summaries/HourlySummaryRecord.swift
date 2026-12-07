import Foundation

/// The sample one quantity type's day of hours becomes: of its group's summary type, from midnight UTC to the next.
enum HourlySummaryRecord {
    /// Nil when there is nothing to write, or the inner type is not a quantity type of `group`: a summary goes only into
    /// the group of what it sums up, as readers require.
    static func make(innerType: String, group: String, unit: String, hours: [HourlySummaryHour], dayStart: Int64, userId: UUID) -> HealthSample? {
        guard !hours.isEmpty, innerType.hasPrefix("HKQuantityTypeIdentifier"), VS1TypeGroups.group(of: innerType) == group,
              let recordType = HourlySummaryType.of(group: group),
              dayStart % HourlySummarizer.dayMicros == 0
        else {
            return nil
        }
        let payload = SamplePayload(kind: .hourlySummary, hourlySummary: HourlySummaryPayload(type: innerType, unit: unit, hours: hours))
        return HealthSample(
            uuid: HourlySummaryIdentity.uuid(userId: userId, type: innerType, dayStart: dayStart),
            type: recordType, startMicros: dayStart, endMicros: dayStart + HourlySummarizer.dayMicros, payload: payload)
    }
}
