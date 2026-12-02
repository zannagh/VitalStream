import Foundation
@testable import VitalStreamKit

/// The server's write endpoints, as far as the phone sees them.
final class FakeQueueDevice: DeviceRequesting {
    struct State {
        var items: [QueuedWrite] = []
        var acks: [(id: String, body: [String: Any])] = []
        var failAcks = false
        var fetches = 0
    }

    let state = Locked(State())

    func send(_ path: String, method: String, body: Data?) async throws -> Data {
        if method == "GET" {
            let items = state.withLock { state -> [QueuedWrite] in
                state.fetches += 1
                return state.items
            }
            let wire = items.map { item -> [String: Any] in
                [
                    "id": item.id.uuidString, "credentialId": item.credentialId.uuidString,
                    "operation": item.operation, "type": item.type, "tier": item.tier,
                    "confirmation": item.confirmation, "expiresAtMs": item.expiresAtMs,
                    "hpkeEnc": item.hpkeEnc.base64EncodedString(), "ciphertext": item.ciphertext.base64EncodedString(),
                    "signature": item.signature.base64EncodedString(),
                ]
            }
            return try JSONSerialization.data(withJSONObject: ["writes": wire])
        }
        if state.withLock({ $0.failAcks }) {
            throw APIError.status(503)
        }
        let json = try JSONSerialization.jsonObject(with: body ?? Data()) as? [String: Any] ?? [:]
        state.withLock { $0.acks.append((path, json)) }
        return Data()
    }
}

/// HealthKit, replaced: records what it was asked and answers with a made-up uuid or a failure.
final class RecordingApplier: WriteApplying {
    let applied = Locked<[VerifiedWrite]>([])
    let result = Locked<Result<UUID, WriteRejection>>(.success(UUID()))

    func apply(_ write: VerifiedWrite, wasApplied: @Sendable (UUID) -> Bool) async throws -> UUID {
        applied.withLock { $0.append(write) }
        return try result.withLock { $0 }.get()
    }
}
