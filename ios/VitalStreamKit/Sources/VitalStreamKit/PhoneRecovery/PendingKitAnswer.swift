import Foundation

/// `GET /sync/v1/phone-manifest/kit`: the hash of the change 4 that waits for this phone.
struct PendingKitAnswer: Decodable, Sendable {
    let manifestHash: Data
}
