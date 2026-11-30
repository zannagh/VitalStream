import Foundation
@testable import VitalStreamKit

/// The owner unpairs while an upload is on its way.
struct WipingDevice: DeviceRequesting {
    let fixture: SyncFixture

    func send(_ path: String, method: String, body: Data?) async throws -> Data {
        let answer = try await fixture.server.send(path, method: method, body: body)
        if method == "POST" {
            try fixture.store.wipe()
        }
        return answer
    }
}
