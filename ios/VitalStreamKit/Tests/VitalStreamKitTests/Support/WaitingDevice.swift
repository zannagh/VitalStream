import Foundation
@testable import VitalStreamKit

/// The fake server behind a queue: `whileWaiting` happens between a request being handed over and its turn.
struct WaitingDevice: DeviceRequesting {
    let server: FakeSyncServer
    let whileWaiting: @Sendable () -> Void

    func send(_ path: String, method: String, body: Data?) async throws -> Data {
        try await server.send(path, method: method, body: body)
    }

    func send(
        _ path: String, method: String, body: Data?, atItsTurn: @escaping @Sendable () async throws -> Void
    ) async throws -> Data {
        whileWaiting()
        try await atItsTurn()
        return try await send(path, method: method, body: body)
    }
}
