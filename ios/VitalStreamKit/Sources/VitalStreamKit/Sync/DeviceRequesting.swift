import Foundation

/// A request made with the device credential. `DeviceSession` is the only real one; it owns the secret rotation.
public protocol DeviceRequesting: Sendable {
    func send(_ path: String, method: String, body: Data?) async throws -> Data
}

extension DeviceSession: DeviceRequesting {}
