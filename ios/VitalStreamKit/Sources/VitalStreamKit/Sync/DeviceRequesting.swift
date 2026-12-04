import Foundation

/// A request made with the device credential. `DeviceSession` is the only real one; it owns the secret rotation.
public protocol DeviceRequesting: Sendable {
    func send(_ path: String, method: String, body: Data?) async throws -> Data

    /// As `send`. `atItsTurn` runs when the request is next to go, after whatever it waited behind, and again before
    /// it is sent a second time; if it throws, nothing more is sent and its error is thrown.
    func send(
        _ path: String, method: String, body: Data?, atItsTurn: @escaping @Sendable () async throws -> Void
    ) async throws -> Data
}

extension DeviceRequesting {
    /// For a requester that queues nothing.
    public func send(
        _ path: String, method: String, body: Data?, atItsTurn: @escaping @Sendable () async throws -> Void
    ) async throws -> Data {
        try await atItsTurn()
        return try await send(path, method: method, body: body)
    }
}

extension DeviceSession: DeviceRequesting {}
