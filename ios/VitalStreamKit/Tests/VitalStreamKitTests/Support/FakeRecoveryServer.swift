import CryptoKit
import Foundation
@testable import VitalStreamKit

/// A server for a recovery: it answers `GET /sync/v1/recovery` with `answer`, records the requests and cancels, and names
/// `head` (the hash of the change 4 it carried out) to the phone once set.
final class FakeRecoveryServer: DeviceRequesting {
    let answer: Locked<Data>
    let requests = Locked([Data]())
    let cancels = Locked(0)
    /// How many requests came, answered or not.
    let asked = Locked(0)
    let head = Locked<Data?>(nil)
    /// Thrown for every request while set: no connection, a busy server, a device it no longer knows.
    let down = Locked<(any Error)?>(nil)
    /// Thrown for sent recoveries only, while set; `requests` counts them as not taken.
    let downForPosts = Locked<(any Error)?>(nil)
    /// Whether a request still waits to be cancelled; otherwise a cancel answers 404.
    let waits = Locked(true)
    /// What `GET /sync/v1/phone-manifest` answers, once set (`serve`).
    private let served = Locked<Data?>(nil)

    init(answer: Data) {
        self.answer = Locked(answer)
    }

    /// The manifest and queue-signing key the server names from now on.
    func serve(_ manifest: Data, queueSigning: Curve25519.Signing.PrivateKey) {
        let answer = try! JSONSerialization.data(withJSONObject: [
            "manifest": manifest.base64EncodedString(),
            "queueSigningKey": queueSigning.publicKey.rawRepresentation.base64EncodedString(),
        ])
        served.withLock { $0 = answer }
    }

    func send(_ path: String, method: String, body: Data?) async throws -> Data {
        asked.withLock { $0 += 1 }
        if let error = down.withLock({ $0 }) {
            throw error
        }
        switch (path, method) {
        case ("sync/v1/recovery", "GET"):
            return answer.withLock { $0 }
        case ("sync/v1/recovery", "POST"):
            if let error = downForPosts.withLock({ $0 }) {
                throw error
            }
            requests.withLock { $0.append(body ?? Data()) }
            return Data(#"{"dueAt":"2026-12-08T10:00:00.123+00:00"}"#.utf8)
        case ("sync/v1/recovery", "DELETE"):
            guard waits.withLock({ $0 }) else {
                throw APIError.status(404)
            }
            cancels.withLock { $0 += 1 }
            return Data()
        case ("sync/v1/phone-move/head", "GET"):
            guard let hash = head.withLock({ $0 }) else {
                throw APIError.status(403)
            }
            return try JSONSerialization.data(withJSONObject: ["counter": 3, "hash": hash.base64EncodedString()])
        case (let path, "GET") where path.hasPrefix("sync/v1/phone-manifest?challenge="):
            guard let answer = served.withLock({ $0 }) else {
                throw APIError.status(503)
            }
            return answer
        default:
            throw APIError.status(403)
        }
    }
}
