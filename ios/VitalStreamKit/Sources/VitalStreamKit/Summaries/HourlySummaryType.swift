import Foundation

/// The phone's hourly summaries for long charts in the browser (docs/web-reading.md): one type per group with quantity
/// types, `VitalStreamSummary<Group>`, in the group it summarizes. They are written by this app, never read from HealthKit.
public enum HourlySummaryType {
    public static let prefix = "VitalStreamSummary"

    /// Every summary type the shared map lists.
    public static var types: [String] {
        VS1TypeGroups.types.filter(isSummaryType)
    }

    public static func isSummaryType(_ type: String) -> Bool {
        type.hasPrefix(prefix) && VS1TypeGroups.group(of: type) != nil
    }

    /// The summary type of `group`, if the map lists one.
    public static func of(group: String) -> String? {
        types.first { VS1TypeGroups.group(of: $0) == group }
    }
}
