/// The two series HealthKit has, and how many points one chunk sample carries.
enum SeriesKind {
    case heartbeat
    case route

    /// Chunks per series. A series with more points is cut off here and the rest counted (`SeriesSummary.omitted`), so
    /// one series costs at most 65 samples and about 2 MiB; deleting it asks for exactly these chunk ids.
    static let maxChunks = 64

    /// Sized so the longest chunk (full-precision fixes) stays under the server's 64 KiB sample limit.
    var pointsPerChunk: Int {
        switch self {
        case .heartbeat: 1_000
        case .route: 500
        }
    }

    init?(type: String) {
        switch type {
        case "HKDataTypeIdentifierHeartbeatSeries": self = .heartbeat
        case "HKWorkoutRouteTypeIdentifier": self = .route
        default: return nil
        }
    }
}
