import CryptoKit
import Foundation

/// The uuids a series is uploaded under: keyed with a secret of this pairing (the sync state's source salt), so the
/// server can neither match a series to HealthKit's own uuid nor work out one chunk's id from another's. A retry derives
/// the same ids; another pairing derives others.
struct SeriesIDs {
    let key: Data

    /// The summary sample of the series HealthKit knows as `series`.
    func summary(of series: UUID) -> UUID {
        derive("series", series, index: nil)
    }

    func chunk(of series: UUID, index: Int) -> UUID {
        derive("chunk", series, index: index)
    }

    private func derive(_ label: String, _ series: UUID, index: Int?) -> UUID {
        var message = Data("VS1/series/\(label)".utf8)
        withUnsafeBytes(of: series.uuid) { message.append(contentsOf: $0) }
        if let index {
            withUnsafeBytes(of: UInt32(index).bigEndian) { message.append(contentsOf: $0) }
        }
        var bytes = Array(HMAC<SHA256>.authenticationCode(for: message, using: SymmetricKey(data: key)).prefix(16))
        bytes[6] = (bytes[6] & 0x0F) | 0x40
        bytes[8] = (bytes[8] & 0x3F) | 0x80
        return UUID(uuid: (
            bytes[0], bytes[1], bytes[2], bytes[3], bytes[4], bytes[5], bytes[6], bytes[7],
            bytes[8], bytes[9], bytes[10], bytes[11], bytes[12], bytes[13], bytes[14], bytes[15]))
    }
}
