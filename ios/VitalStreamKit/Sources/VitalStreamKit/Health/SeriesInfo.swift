import HealthKit

/// What a series sample says about itself, apart from its points.
struct SeriesInfo: Equatable {
    let uuid: UUID
    let start: Date
    let end: Date
    let count: Int
    let sourceName: String?
    let sourceBundleId: String?
    let metadata: [String: String]?

    init(
        uuid: UUID, start: Date, end: Date, count: Int, sourceName: String?, sourceBundleId: String?,
        metadata: [String: String]?
    ) {
        self.uuid = uuid
        self.start = start
        self.end = end
        self.count = count
        self.sourceName = sourceName
        self.sourceBundleId = sourceBundleId
        self.metadata = metadata
    }

    init(_ sample: HKSeriesSample) {
        self.init(
            uuid: sample.uuid, start: sample.startDate, end: sample.endDate, count: sample.count,
            sourceName: sample.sourceRevision.source.name,
            sourceBundleId: sample.sourceRevision.source.bundleIdentifier,
            metadata: sample.metadata.map { $0.mapValues(HealthSampleMapper.text) })
    }
}
