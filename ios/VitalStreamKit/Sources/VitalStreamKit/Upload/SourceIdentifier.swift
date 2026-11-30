import CryptoKit
import Foundation

/// The `source_id` column: a UUID made from the source app's bundle id and a random salt that never leaves the phone,
/// so the server can tell sources apart without being able to guess which app one is.
enum SourceIdentifier {
    static func make(bundleId: String, salt: Data) -> UUID {
        let mac = HMAC<SHA256>.authenticationCode(for: Data(bundleId.utf8), using: SymmetricKey(data: salt))
        var bytes = Array(mac.prefix(16))
        bytes[6] = (bytes[6] & 0x0f) | 0x80
        bytes[8] = (bytes[8] & 0x3f) | 0x80
        return NSUUID(uuidBytes: bytes) as UUID
    }
}
