import CryptoKit
import Foundation
@testable import VitalStreamKit

/// A server for a recovery: it answers `GET /sync/v1/recovery` with `answer`, records the requests and cancels, and names
/// `head` (the hash of the change 4 it carried out) to the phone once set.
final class FakeRecoveryServer: DeviceRequesting {
    let answer: Locked<Data>
    let requests = Locked([Data]())
    let cancels = Locked(0)
    let head = Locked<Data?>(nil)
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
        switch (path, method) {
        case ("sync/v1/recovery", "GET"):
            return answer.withLock { $0 }
        case ("sync/v1/recovery", "POST"):
            requests.withLock { $0.append(body ?? Data()) }
            return Data(#"{"dueAt":"2026-12-08T10:00:00.123+00:00"}"#.utf8)
        case ("sync/v1/recovery", "DELETE"):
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
