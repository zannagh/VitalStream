import CryptoKit
import Foundation

/// The uuid of a series' chunk sample: fixed by the series and the index, so a retry sends the same sample, and so a
/// deleted series can name its chunks without knowing how many there were.
enum SeriesChunkID {
    static func make(series: UUID, index: Int) -> UUID {
        var hasher = SHA256()
        hasher.update(data: Data("VS1/series-chunk".utf8))
        withUnsafeBytes(of: series.uuid) { hasher.update(bufferPointer: $0) }
        hasher.update(data: Data(withUnsafeBytes(of: UInt32(index).bigEndian) { Array($0) }))
        var bytes = Array(hasher.finalize().prefix(16))
        bytes[6] = (bytes[6] & 0x0F) | 0x50
        bytes[8] = (bytes[8] & 0x3F) | 0x80
        return UUID(uuid: (
            bytes[0], bytes[1], bytes[2], bytes[3], bytes[4], bytes[5], bytes[6], bytes[7],
            bytes[8], bytes[9], bytes[10], bytes[11], bytes[12], bytes[13], bytes[14], bytes[15]))
    }

    /// Every chunk id a series can have.
    static func all(for series: UUID) -> [UUID] {
        (0..<SeriesKind.maxChunks).map { make(series: series, index: $0) }
    }
}
