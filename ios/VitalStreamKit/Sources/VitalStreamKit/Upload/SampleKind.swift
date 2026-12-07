/// What sort of HealthKit sample a payload describes.
public enum SampleKind: String, Sendable, Codable {
    case quantity
    case category
    case workout
    /// Blood pressure or food: one record with its member samples inside.
    case correlation
    /// A heartbeat series or workout route: the summary record (count, chunks), without the points.
    case series
    /// A bounded slice of one series' points; a sample of its own, of the series' type.
    case seriesChunk
    /// An opt-in location point (see `ContextEvent`); never read from Health.
    case location
    /// An opt-in device event: Wi-Fi connected or disconnected, charging started or stopped.
    case deviceEvent
    /// One quantity type's hours of one UTC day, written by this app for long charts (`HourlySummaryPayload`).
    case hourlySummary
}
