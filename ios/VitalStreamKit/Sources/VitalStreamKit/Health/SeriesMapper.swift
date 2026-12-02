import Foundation

/// A series as the samples it uploads as: the summary record, then its points in chunks.
enum SeriesMapper {
    /// `points` is nil when HealthKit would not give them: the record then says so and has no chunks.
    static func records(_ info: SeriesInfo, as type: String, kind: SeriesKind, points: [[Double]]?) -> [HealthSample] {
        let kept = Array((points ?? []).prefix(kind.pointsPerChunk * SeriesKind.maxChunks))
        let chunks = stride(from: 0, to: kept.count, by: kind.pointsPerChunk).enumerated().map { index, from in
            chunk(info, as: type, kind: kind, index: index, points: Array(kept[from..<min(from + kind.pointsPerChunk, kept.count)]))
        }
        let omitted = (points?.count ?? 0) - kept.count
        let payload = SamplePayload(
            kind: .series,
            sourceName: info.sourceName,
            sourceBundleId: info.sourceBundleId,
            metadata: info.metadata,
            series: SeriesSummary(
                count: info.count, chunks: chunks.count, omitted: omitted > 0 ? omitted : nil,
                incomplete: points == nil ? true : nil))
        let summary = HealthSample(
            uuid: info.uuid, type: type, startMicros: HealthSample.micros(info.start),
            endMicros: HealthSample.micros(info.end), payload: payload)
        return [summary] + chunks
    }

    private static func chunk(
        _ info: SeriesInfo, as type: String, kind: SeriesKind, index: Int, points: [[Double]]
    ) -> HealthSample {
        let rounded = SeriesPoints.rounded(points, kind: kind)
        let first = info.start.addingTimeInterval(rounded.first?.first ?? 0)
        let last = info.start.addingTimeInterval(rounded.last?.first ?? 0)
        return HealthSample(
            uuid: SeriesChunkID.make(series: info.uuid, index: index), type: type,
            startMicros: HealthSample.micros(first), endMicros: max(HealthSample.micros(first), HealthSample.micros(last)),
            payload: SamplePayload(
                kind: .seriesChunk, sourceName: info.sourceName, sourceBundleId: info.sourceBundleId,
                chunk: SeriesChunk(series: info.uuid, index: index, points: rounded)))
    }
}
