import Foundation
@testable import VitalStreamKit

/// A server for a new kit: it records the change 4 it was sent, answers it with a receipt, or refuses it (409); and names
/// `head` to the phone once set.
final class FakeKitServer: DeviceRequesting {
    let renewals = Locked([Data]())
    let refuse = Locked(false)
    let head = Locked<Data?>(nil)

    func send(_ path: String, method: String, body: Data?) async throws -> Data {
        switch (path, method) {
        case ("sync/v1/phone-manifest/kit", "POST"):
            if refuse.withLock({ $0 }) {
                throw APIError.status(409)
            }
            renewals.withLock { $0.append(body ?? Data()) }
            return Data(#"{"counter":3,"hash":"AA=="}"#.utf8)
        case ("sync/v1/phone-move/head", "GET"):
            guard let hash = head.withLock({ $0 }) else {
                throw APIError.status(404)
            }
            return try JSONSerialization.data(withJSONObject: ["counter": 3, "hash": hash.base64EncodedString()])
        default:
            throw APIError.status(403)
        }
    }
}
