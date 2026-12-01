/// Whether the app has asked for read access to a type. iOS never tells an app whether reading was allowed.
public enum HealthRequestStatus: String, Sendable {
    case notAsked = "Not asked yet"
    case asked = "Asked"
    case unknown = "Unknown"
}
