import Foundation

/// Sends sealed batches and deletions. A retry sends the very same bytes, so the server answers a batch it already
/// stored with the stored result.
struct BatchUploader: Sendable {
    static let attempts = 3
    static let maxDeletes = 500
    /// A longer `Retry-After` ends the sync; a later one picks it up.
    static let longestWait = 60

    let device: any DeviceRequesting
    let wait: @Sendable (Duration) async throws -> Void

    func upload(_ batch: UploadBatch) async throws {
        try await post("sync/v1/batches", body: try JSONEncoder().encode(batch))
    }

    /// Tombstones deleted samples; the server ignores those this phone never uploaded.
    func delete(_ uuids: [UUID]) async throws {
        for start in stride(from: 0, to: uuids.count, by: Self.maxDeletes) {
            let chunk = Array(uuids[start..<min(start + Self.maxDeletes, uuids.count)])
            try await post("sync/v1/deletes", body: try JSONEncoder().encode(["uuids": chunk]))
        }
    }

    private func post(_ path: String, body: Data) async throws {
        var attempt = 1
        while true {
            do {
                _ = try await device.send(path, method: "POST", body: body)
                return
            } catch {
                guard attempt < Self.attempts, let delay = Self.delay(after: error, attempt: attempt) else {
                    throw SyncErrors.stop(for: error)
                }
                attempt += 1
                try await wait(.seconds(delay))
            }
        }
    }

    /// Seconds before the next try, or nil when this error is not worth one.
    static func delay(after error: any Error, attempt: Int) -> Int? {
        switch error {
        case is URLError, APIError.status(500), APIError.status(502), APIError.status(504):
            attempt * 2
        case APIError.retryLater(let after):
            (after ?? attempt * 5) <= longestWait ? max(after ?? attempt * 5, 1) : nil
        default:
            nil
        }
    }
}
