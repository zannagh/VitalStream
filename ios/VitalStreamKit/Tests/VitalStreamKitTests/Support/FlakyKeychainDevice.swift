import Foundation
@testable import VitalStreamKit

/// The Keychain cannot be read for a moment, starting right after the first upload.
struct FlakyKeychainDevice: DeviceRequesting {
    let fixture: SyncFixture

    func send(_ path: String, method: String, body: Data?) async throws -> Data {
        let answer = try await fixture.server.send(path, method: method, body: body)
        if method == "POST" {
            fixture.store.fail(true)
        }
        return answer
    }
}
