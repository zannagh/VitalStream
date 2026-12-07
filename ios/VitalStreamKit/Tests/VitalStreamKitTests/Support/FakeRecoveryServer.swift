import Foundation
@testable import VitalStreamKit

/// A server for a recovery: it answers `GET /sync/v1/recovery` with `answer`, records the requests and cancels, and names
/// `head` (the hash of the change 4 it carried out) to the phone once set.
final class FakeRecoveryServer: DeviceRequesting {
    let answer: Locked<Data>
    let requests = Locked([Data]())
    let cancels = Locked(0)
    let head = Locked<Data?>(nil)

    init(answer: Data) {
        self.answer = Locked(answer)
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
        default:
            throw APIError.status(403)
        }
    }
}
