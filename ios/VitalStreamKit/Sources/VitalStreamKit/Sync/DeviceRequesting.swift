import Foundation

/// A request made with the device credential. `DeviceSession` is the only real one; it owns the secret rotation.
public protocol DeviceRequesting: Sendable {
    func send(_ path: String, method: String, body: Data?) async throws -> Data

    /// As `send`. `atItsTurn` runs when the request is next to go, after whatever it waited behind, and again before
    /// it is sent a second time; if it throws, nothing more is sent and its error is thrown.
    func send(
        _ path: String, method: String, body: Data?, atItsTurn: @escaping @Sendable () async throws -> Void
    ) async throws -> Data

    /// As `send`, but an endpoint's own refusal (a 409 with a reason) is thrown as `DeviceEndpointRefusal`, for a caller
    /// that acts only on a refusal the endpoint itself made.
    func sendReadingRefusal(_ path: String, method: String, body: Data?) async throws -> Data

    /// Both of the above: an endpoint's refusal is read, and `atItsTurn` runs before every time it is sent.
    func sendReadingRefusal(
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

    /// For a requester that cannot tell an endpoint's refusal from any other: it never throws `DeviceEndpointRefusal`.
    public func sendReadingRefusal(_ path: String, method: String, body: Data?) async throws -> Data {
        try await send(path, method: method, body: body)
    }

    /// For a requester that queues nothing.
    public func sendReadingRefusal(
        _ path: String, method: String, body: Data?, atItsTurn: @escaping @Sendable () async throws -> Void
    ) async throws -> Data {
        try await atItsTurn()
        return try await sendReadingRefusal(path, method: method, body: body)
    }
}

extension DeviceSession: DeviceRequesting {}
