import Foundation

/// A series as the samples it uploads as: the summary record, then its points in chunks.
enum SeriesMapper {
    /// Every chunk carries the series' own start and end and is padded to one size, so the server cannot read the
    /// length of a series' parts from times or sizes (only how many chunks there are). `points` are the points HealthKit
    /// holds, in order; the series' `count` decides how many were left out beyond the cap.
    static func records(
        _ info: SeriesInfo, as type: String, kind: SeriesKind, points: [[Double]], ids: SeriesIDs
    ) -> [HealthSample] {
        let kept = Array(points.prefix(kind.pointsPerChunk * SeriesKind.maxChunks))
        let summaryId = ids.summary(of: info.uuid)
        let chunks = stride(from: 0, to: kept.count, by: kind.pointsPerChunk).enumerated().map { index, from in
            chunk(
                info, as: type, kind: kind, series: summaryId, id: ids.chunk(of: info.uuid, index: index), index: index,
                points: Array(kept[from..<min(from + kind.pointsPerChunk, kept.count)]))
        }
        let payload = SamplePayload(
            kind: .series,
            sourceName: info.sourceName,
            sourceBundleId: info.sourceBundleId,
            metadata: info.metadata,
            series: SeriesSummary(
                count: info.count, chunks: chunks.count, omitted: info.count > kept.count ? info.count - kept.count : nil))
        let summary = HealthSample(
            uuid: summaryId, type: type, startMicros: HealthSample.micros(info.start),
            endMicros: HealthSample.micros(info.end), payload: payload)
        return [summary] + chunks
    }

    private static func chunk(
        _ info: SeriesInfo, as type: String, kind: SeriesKind, series: UUID, id: UUID, index: Int, points: [[Double]]
    ) -> HealthSample {
        var payload = SamplePayload(
            kind: .seriesChunk, sourceName: info.sourceName, sourceBundleId: info.sourceBundleId,
            chunk: SeriesChunk(series: series, index: index, points: SeriesPoints.rounded(points, kind: kind)))
        SeriesPadding.fill(&payload, to: kind.chunkBytes)
        return HealthSample(
            uuid: id, type: type, startMicros: HealthSample.micros(info.start),
            endMicros: HealthSample.micros(info.end), payload: payload)
    }
}
