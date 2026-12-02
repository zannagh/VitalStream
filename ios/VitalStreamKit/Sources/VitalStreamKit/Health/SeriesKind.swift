/// The two series HealthKit has, and how many points one chunk sample carries.
enum SeriesKind {
    case heartbeat
    case route

    /// Chunks per series. A series with more points is cut off here and the rest counted (`SeriesSummary.omitted`), so
    /// one series costs at most 65 samples and about 2 MiB; deleting it asks for exactly these chunk ids.
    static let maxChunks = 64

    /// The most points of a series that are sent.
    static func cap(_ kind: SeriesKind) -> Int {
        kind.pointsPerChunk * maxChunks
    }

    /// Sized so the longest chunk (full-precision fixes) stays under the server's 64 KiB sample limit.
    var pointsPerChunk: Int {
        switch self {
        case .heartbeat: 1_000
        case .route: 500
        }
    }

    /// The size every chunk of the kind is padded to (its encoded payload, before the 64-byte buckets): the fullest chunk
    /// fits with room to spare, and under the server's 64 KiB sample limit.
    var chunkBytes: Int {
        switch self {
        case .heartbeat: 16 * 1024
        case .route: 48 * 1024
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
