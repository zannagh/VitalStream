import Foundation

/// The pin of the last accepted manifest, bound to the pairing it was made under, so one left over from an earlier
/// pairing never counts.
struct StoredManifestPin: Codable {
    let deviceId: UUID
    let pin: ManifestPin
}
