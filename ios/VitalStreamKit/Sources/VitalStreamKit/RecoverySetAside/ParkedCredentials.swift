import Foundation

/// The device credentials of a recovery that is set aside, byte for byte, the secret rotation's state with them: a server
/// that already took the pending secret accepts no other.
struct ParkedCredentials: Codable, Equatable, Sendable {
    let pairing: Data
    let deviceKey: Data
    let deviceSecret: Data
    let pendingSecret: Data?
    let pendingAcknowledged: Data?
}
