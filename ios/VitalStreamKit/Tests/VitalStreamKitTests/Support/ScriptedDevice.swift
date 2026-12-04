import Foundation
@testable import VitalStreamKit

/// The fake server behind a script: `batch` sees every batch before the server does and refuses it by throwing.
struct ScriptedDevice: DeviceRequesting {
    let server: FakeSyncServer
    var refuseDeletes = false
    let batch: @Sendable (UploadBatch) throws -> Void
    var posted: @Sendable () -> Void = {}

    init(
        server: FakeSyncServer, refuseDeletes: Bool = false,
        batch: @escaping @Sendable (UploadBatch) throws -> Void, posted: @escaping @Sendable () -> Void = {}
    ) {
        self.server = server
        self.refuseDeletes = refuseDeletes
        self.batch = batch
        self.posted = posted
    }

    func send(_ path: String, method: String, body: Data?) async throws -> Data {
        if method == "POST", path.hasSuffix("batches"), let body {
            posted()
            try batch(try JSONDecoder().decode(UploadBatch.self, from: body))
        }
        if method == "POST", path.hasSuffix("deletes"), refuseDeletes {
            posted()
            throw APIError.retryLater(after: 1)
        }
        return try await server.send(path, method: method, body: body)
    }
}
