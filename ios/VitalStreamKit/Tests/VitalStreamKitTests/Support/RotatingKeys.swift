import Foundation
@testable import VitalStreamKit

/// Rotates the group keys just before the first upload reaches the server.
struct RotatingKeys: DeviceRequesting {
    let server: FakeSyncServer

    func send(_ path: String, method: String, body: Data?) async throws -> Data {
        if method == "POST" {
            server.state.withLock {
                if $0.groupEpoch == 1 {
                    $0.groupEpoch = 2
                    $0.counter += 1
                }
            }
        }
        return try await server.send(path, method: method, body: body)
    }
}
