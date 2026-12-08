import CryptoKit
import Foundation

/// The uuids a series is uploaded under. The key is the series' own HealthKit uuid, which the server never sees (a
/// series is uploaded under other ids), so the server can neither match a series to HealthKit's uuid nor work out one
/// chunk's id from the summary's or another chunk's. Nothing else goes in: the ids are the same on every pairing, after
/// a re-pairing and after a key rotation, so the server's refusal of samples it holds keeps working and the phone's
/// deletes reach the copies uploaded earlier.
enum SeriesIDs {
    /// The summary sample of the series HealthKit knows as `series`.
    static func summary(of series: UUID) -> UUID {
        derive("series", series, index: nil)
    }

    static func chunk(of series: UUID, index: Int) -> UUID {
        derive("chunk", series, index: index)
    }

    /// The context event at a workout route's first (`end` false) or last point: the same on every sync, so the server
    /// refuses it when it holds it already.
    static func workoutMark(of series: UUID, end: Bool) -> UUID {
        derive(end ? "workoutEnd" : "workoutStart", series, index: nil)
    }

    /// The context event of a workout route's fix at `index`, as `workoutMark`: the same on every sync.
    static func workoutRoutePoint(of series: UUID, index: Int) -> UUID {
        derive("routePoint", series, index: index)
    }

    private static func derive(_ label: String, _ series: UUID, index: Int?) -> UUID {
        var message = Data("VS1/series/\(label)".utf8)
        if let index {
            withUnsafeBytes(of: UInt32(index).bigEndian) { message.append(contentsOf: $0) }
        }
        let key = withUnsafeBytes(of: series.uuid) { SymmetricKey(data: Data($0)) }
        var bytes = Array(HMAC<SHA256>.authenticationCode(for: message, using: key).prefix(16))
        bytes[6] = (bytes[6] & 0x0F) | 0x40
        bytes[8] = (bytes[8] & 0x3F) | 0x80
        return UUID(uuid: (
            bytes[0], bytes[1], bytes[2], bytes[3], bytes[4], bytes[5], bytes[6], bytes[7],
            bytes[8], bytes[9], bytes[10], bytes[11], bytes[12], bytes[13], bytes[14], bytes[15]))
    }
}
