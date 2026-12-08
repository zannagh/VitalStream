import Foundation
@testable import VitalStreamKit

/// A server for a move between phones: it keeps the old phone's handoff and gives it to the new phone, answers the recovery
/// seal read with `answer`, records the change the new phone sends, and tells the old phone it was unpaired once `moved`.
final class FakeHandoffServer: DeviceRequesting {
    let answer: Locked<Data>
    let handoff = Locked<[String: Any]?>(nil)
    let changes = Locked([Data]())
    let moved = Locked(false)

    init(answer: Data) {
        self.answer = Locked(answer)
    }

    func send(_ path: String, method: String, body: Data?) async throws -> Data {
        switch (path, method) {
        case ("sync/v1/handoff", "POST"):
            let object = try JSONSerialization.jsonObject(with: body ?? Data()) as? [String: Any]
            handoff.withLock { $0 = object }
            return Data()
        case ("sync/v1/handoff", "GET"):
            guard let stored = handoff.withLock({ $0 }) else {
                throw APIError.status(404)
            }
            return try JSONSerialization.data(withJSONObject: [
                "handoffId": stored["handoffId"] ?? "", "enc": stored["enc"] ?? "", "ciphertext": stored["ciphertext"] ?? "",
            ])
        case ("sync/v1/recovery", "GET"):
            return answer.withLock { $0 }
        case ("sync/v1/handoff/change", "POST"):
            changes.withLock { $0.append(body ?? Data()) }
            moved.withLock { $0 = true }
            return Data(#"{"counter":3,"hash":"AA=="}"#.utf8)
        case ("sync/v1/phone-move/head", "GET"):
            if moved.withLock({ $0 }) {
                throw DeviceSessionError.unpaired
            }
            return Data(#"{"counter":2,"hash":"AA=="}"#.utf8)
        default:
            throw APIError.status(403)
        }
    }
}
