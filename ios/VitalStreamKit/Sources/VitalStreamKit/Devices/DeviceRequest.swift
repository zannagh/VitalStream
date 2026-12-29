import Foundation

/// One request to be made with the device credential.
struct DeviceRequest: Sendable {
    let path: String
    let method: String
    let body: Data?
    /// Whether an endpoint's own refusal (a 409 with a `reason`) is thrown as `DeviceEndpointRefusal`.
    var readsRefusal = false
    /// Sensitive requests can be bound to the pairing that authorized them, even if they wait in the queue.
    var pairing: PairingRecord?
}
