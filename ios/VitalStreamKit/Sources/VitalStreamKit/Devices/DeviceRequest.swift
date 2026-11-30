import Foundation

/// One request to be made with the device credential.
struct DeviceRequest: Sendable {
    let path: String
    let method: String
    let body: Data?
}
