/// What sort of HealthKit sample a payload describes.
public enum SampleKind: String, Sendable, Codable {
    case quantity
    case category
    case workout
    /// Blood pressure or food: one record with its member samples inside.
    case correlation
}
