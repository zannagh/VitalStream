import CryptoKit
import Foundation
@testable import VitalStreamKit

/// A server for a new kit. `reply` decides what the upload does: taken and answered, refused (the intake's final 409),
/// answered with some other refusal (`rejected`), busy (503, nothing
/// taken), lost before the server (no head), taken with the answer lost, or taken and then answered 500 (the head names
/// it in both). `headReachable` false makes the head
/// question fail too, as when the phone is offline.
final class FakeKitServer: DeviceRequesting {
    enum Reply {
        case taken, refused, busy, lostBefore, lostAfter, takenThenFails, held
        case rejected(FakeRefusal)
    }

    let reply = Locked(Reply.taken)
    let headReachable = Locked(true)
    let renewals = Locked([Data]())
    let head = Locked<Data?>(nil)
    let cancels = Locked(0)
    /// The hash of the change 4 the server holds as a new kit waiting its 24 hours.
    let waiting = Locked<Data?>(nil)

    func send(_ path: String, method: String, body: Data?) async throws -> Data {
        try await answer(path, method: method, body: body, readingRefusal: false)
    }

    func sendReadingRefusal(_ path: String, method: String, body: Data?) async throws -> Data {
        try await answer(path, method: method, body: body, readingRefusal: true)
    }

    private func answer(_ path: String, method: String, body: Data?, readingRefusal: Bool) async throws -> Data {
        switch (path, method) {
        case ("sync/v1/phone-manifest/kit", "POST"):
            return try upload(body ?? Data(), readingRefusal: readingRefusal)
        case ("sync/v1/phone-manifest/kit", "GET"):
            guard let hash = waiting.withLock({ $0 }) else {
                throw APIError.status(404)
            }
            return try JSONSerialization.data(withJSONObject: ["manifestHash": hash.base64EncodedString(), "dueAt": "2026-12-09T10:00:00Z"])
        case ("sync/v1/phone-manifest/kit", "DELETE"):
            guard waiting.withLock({ $0 }) != nil else {
                throw APIError.status(404)
            }
            waiting.withLock { $0 = nil }
            return Data()
        case ("sync/v1/recovery", "DELETE"):
            cancels.withLock { $0 += 1 }
            return Data()
        case ("sync/v1/phone-move/head", "GET"):
            guard headReachable.withLock({ $0 }) else {
                throw URLError(.notConnectedToInternet)
            }
            guard let hash = head.withLock({ $0 }) else {
                throw APIError.status(404)
            }
            return try JSONSerialization.data(withJSONObject: ["counter": 3, "hash": hash.base64EncodedString()])
        default:
            throw APIError.status(403)
        }
    }

    private func upload(_ body: Data, readingRefusal: Bool) throws -> Data {
        let manifest = try Self.manifest(body)
        switch reply.withLock({ $0 }) {
        case .taken:
            renewals.withLock { $0.append(manifest) }
            head.withLock { $0 = Data(SHA256.hash(data: manifest)) }
            return Data(#"{"counter":3,"hash":"AA=="}"#.utf8)
        case .refused:
            throw FakeRefusal.intake("Rollback").surfaced(readingRefusal: readingRefusal)
        case .rejected(let refusal):
            throw refusal.surfaced(readingRefusal: readingRefusal)
        case .busy:
            throw APIError.status(503)
        case .held:
            renewals.withLock { $0.append(manifest) }
            waiting.withLock { $0 = Data(SHA256.hash(data: manifest)) }
            return Data(#"{"dueAt":"2026-12-09T10:00:00Z"}"#.utf8)
        case .takenThenFails:
            renewals.withLock { $0.append(manifest) }
            head.withLock { $0 = Data(SHA256.hash(data: manifest)) }
            throw APIError.status(500)
        case .lostBefore:
            throw URLError(.networkConnectionLost)
        case .lostAfter:
            renewals.withLock { $0.append(manifest) }
            head.withLock { $0 = Data(SHA256.hash(data: manifest)) }
            throw URLError(.networkConnectionLost)
        }
    }

    static func manifest(_ body: Data) throws -> Data {
        guard let object = try JSONSerialization.jsonObject(with: body) as? [String: Any],
              let text = object["manifest"] as? String, let manifest = Data(base64Encoded: text)
        else {
            throw VS1Error.malformedEncoding
        }
        return manifest
    }
}
