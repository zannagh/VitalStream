import CryptoKit
import Foundation

/// A summary's uuid, made from the account, the inner quantity type and the day only, so a retry, a crash or a reinstall
/// gets the same one and the server refuses the second write. The server could guess the inner type from it; it sees
/// every raw sample's type and time already, so it learns nothing new.
enum HourlySummaryIdentity {
    static func uuid(userId: UUID, type: String, dayStart: Int64) -> UUID {
        let message = Data("VS1\u{0}hourly-summary\u{0}\(userId.uuidString.lowercased())\u{0}\(type)\u{0}\(dayStart)".utf8)
        var bytes = Array(SHA256.hash(data: message).prefix(16))
        bytes[6] = (bytes[6] & 0x0f) | 0x80
        bytes[8] = (bytes[8] & 0x3f) | 0x80
        return NSUUID(uuidBytes: bytes) as UUID
    }
}
