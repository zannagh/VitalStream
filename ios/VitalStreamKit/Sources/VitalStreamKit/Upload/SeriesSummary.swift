/// What a series record says about its points: how many HealthKit holds, how many chunks carry them, and what is
/// missing. Sealed with the payload, so the server sees none of it.
public struct SeriesSummary: Equatable, Sendable, Codable {
    /// The points HealthKit reports for the series.
    public var count: Int
    /// The chunk samples uploaded for it.
    public var chunks: Int
    /// Points cut off because the series is longer than the app sends (`SeriesKind.maxChunks` chunks).
    public var omitted: Int?
    /// The points could not be read; the record is all that is known of the series.
    public var incomplete: Bool?

    public init(count: Int, chunks: Int, omitted: Int? = nil, incomplete: Bool? = nil) {
        self.count = count
        self.chunks = chunks
        self.omitted = omitted
        self.incomplete = incomplete
    }
}
