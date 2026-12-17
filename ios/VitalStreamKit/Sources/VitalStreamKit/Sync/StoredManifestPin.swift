import Foundation

/// The pin of the last accepted manifest of a phone paired the old way, bound to the pairing it was made under, so one
/// left over from an earlier pairing never counts. Only read now: nothing stores a new one.
struct StoredManifestPin: Codable {
    let deviceId: UUID
    let pin: ManifestPin
}
