import Foundation

/// The answer of `GET /sync/v1/manifest`: the signed manifest and the queue-signing key's statement that it is current.
struct ManifestEnvelope: Codable {
    let manifest: Data
    let issuedAtMs: Int64
    let freshnessSignature: Data
}
