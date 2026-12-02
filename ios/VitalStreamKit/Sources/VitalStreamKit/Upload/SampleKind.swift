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
}
