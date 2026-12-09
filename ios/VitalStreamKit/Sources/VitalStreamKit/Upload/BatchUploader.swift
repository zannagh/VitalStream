import Foundation

/// Sends sealed batches and deletions. A retry sends the very same bytes, so the server answers a batch it already
/// stored with the stored result.
struct BatchUploader: Sendable {
    static let attempts = 3
    static let busyAttempts = 12
    /// Seconds one request waits for a busy server in all.
    static let busyBudget = 130
    static let maxDeletes = 500
    /// A longer `Retry-After` pauses uploads until then (`SyncStop.limitReached`); the anchors stay.
    static let longestWait = 60
    /// However long the server asks for, uploads pause at most this long (a day and a half).
    static let longestPause = 36 * 3600

    let device: any DeviceRequesting
    let wait: @Sendable (Duration) async throws -> Void
    let now: @Sendable () -> Date

    /// `mayGo` is asked for every attempt, retries too, when the request's turn came: false drops the batch (the result
    /// is then nil), and it throws when this sync may not send now. The result is how many of the batch's samples the
    /// server sealed again in place (the history re-sync under phone keys; 0 otherwise).
    func upload(_ batch: UploadBatch, mayGo: @escaping @Sendable () async throws -> Bool) async throws -> Int? {
        guard let answer = try await post("sync/v1/batches", body: try JSONEncoder().encode(batch), mayGo: mayGo) else {
            return nil
        }
        return (try? JSONDecoder().decode(Answer.self, from: answer))?.resealed ?? 0
    }

    private struct Answer: Decodable {
        let resealed: Int?
    }

    /// Tombstones deleted samples; the server ignores those this phone never uploaded.
    func delete(_ uuids: [UUID], mayGo: @escaping @Sendable () async throws -> Bool) async throws {
        for start in stride(from: 0, to: uuids.count, by: Self.maxDeletes) {
            let chunk = Array(uuids[start..<min(start + Self.maxDeletes, uuids.count)])
            let body = try JSONEncoder().encode(["uuids": chunk])
            guard try await post("sync/v1/deletes", body: body, mayGo: mayGo) != nil else {
                return
            }
        }
    }

    private func post(
        _ path: String, body: Data, mayGo: @escaping @Sendable () async throws -> Bool
    ) async throws -> Data? {
        var failures = 0
        var refusals = 0
        var busyWaited = 0
        while true {
            SyncProgress.report()
            do {
                return try await device.send(path, method: "POST", body: body) {
                    guard try await mayGo() else {
                        throw DeviceSessionError.withdrawn
                    }
                }
            } catch DeviceSessionError.withdrawn {
                return nil
            } catch {
                let delay: Int?
                if case APIError.retryLater(let after) = error {
                    refusals += 1
                    delay = Self.delay(afterRefusal: refusals, asked: after, waited: busyWaited)
                    busyWaited += delay ?? 0
                } else {
                    failures += 1
                    delay = Self.delay(after: error, failures: failures)
                }
                guard let delay else {
                    throw stop(for: error)
                }
                SyncProgress.report()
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
    static func delay(after error: any Error, failures: Int) -> Int? {
        guard failures < attempts else {
            return nil
        }
        return switch error {
        case URLError.cancelled:
            nil
        case is URLError, APIError.status(500), APIError.status(502), APIError.status(504):
            failures * 2
        default:
            nil
        }
    }

    /// Seconds before the next try after the server said it is busy (429, 503). It may still be working on requests
    /// this phone gave up on, which it counts as in flight, so a short wait is repeated for about two minutes: at most
    /// `busyBudget` seconds, whatever the server asks for.
    static func delay(afterRefusal count: Int, asked: Int?, waited: Int) -> Int? {
        guard count < busyAttempts, (asked ?? 0) <= longestWait else {
            return nil
        }
        let delay = max(asked ?? 5, min(1 << min(count - 1, 4), 15))
        return waited + delay <= busyBudget ? delay : nil
    }
}
