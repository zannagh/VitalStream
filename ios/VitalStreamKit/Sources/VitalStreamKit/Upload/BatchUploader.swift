import Foundation

/// Sends sealed batches and deletions. A retry sends the very same bytes, so the server answers a batch it already
/// stored with the stored result.
struct BatchUploader: Sendable {
    static let attempts = 3
    static let maxDeletes = 500
    /// A longer `Retry-After` pauses uploads until then (`SyncStop.limitReached`); the anchors stay.
    static let longestWait = 60
    /// However long the server asks for, uploads pause at most this long (a day and a half).
    static let longestPause = 36 * 3600

    let device: any DeviceRequesting
    let wait: @Sendable (Duration) async throws -> Void
    let now: @Sendable () -> Date
    let activity: SyncActivity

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
            activity.step()
            do {
                _ = try await device.send(path, method: "POST", body: body)
                return
            } catch {
                guard attempt < Self.attempts, let delay = Self.delay(after: error, attempt: attempt) else {
                    throw stop(for: error)
                }
                attempt += 1
                activity.step()
                try await wait(.seconds(delay))
            }
        }
    }

    /// A refusal that asks for a long pause becomes `limitReached`, so the sync waits instead of asking again at once.
    private func stop(for error: any Error) -> any Error {
        switch error {
        case APIError.retryLater(let after?) where after > Self.longestWait:
            SyncStop.limitReached(until: now().addingTimeInterval(TimeInterval(min(after, Self.longestPause))))
        default:
            SyncErrors.stop(for: error)
        }
    }

    /// Seconds before the next try, or nil when this error is not worth one.
    static func delay(after error: any Error, attempt: Int) -> Int? {
        switch error {
        case URLError.cancelled:
            nil
        case is URLError, APIError.status(500), APIError.status(502), APIError.status(504):
            attempt * 2
        case APIError.retryLater(let after):
            (after ?? attempt * 5) <= longestWait ? max(after ?? attempt * 5, 1) : nil
        default:
            nil
        }
    }
}
