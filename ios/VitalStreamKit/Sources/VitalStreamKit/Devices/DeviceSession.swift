import Foundation

/// Every request made with the device credential, one at a time, with the two-phase secret rotation (N4):
///
/// * The next secret is stored as pending **before** its hash is first sent along with a request made with the current
///   secret. There is only one pending secret until it is promoted, so retries send the same hash.
/// * While one is pending it is always tried first. If the server has it, that use promotes it; if not, the answer is
///   a harmless 401 and the current secret is used. So a retired secret is never presented again, which after the
///   server's grace period would unpair the phone.
public actor DeviceSession {
    static let nextSecretHeader = "VitalStream-Next-Secret-Hash"

    private let store: any CredentialStore
    private let session: URLSession
    private var tail: Task<Void, Never>?

    public init(store: any CredentialStore, session: URLSession = APISession.make()) {
        self.store = store
        self.session = session
    }

    /// Sends one request; requests queue up so rotation steps never interleave.
    @discardableResult
    public func send(_ path: String, method: String, body: Data? = nil) async throws -> Data {
        let previous = tail
        let task = Task {
            await previous?.value
            return try await self.perform(path, method: method, body: body)
        }
        tail = Task { _ = await task.result }
        return try await task.value
    }

    private func perform(_ path: String, method: String, body: Data?) async throws -> Data {
        guard let record = try store.read(.pairing).map({ try JSONDecoder().decode(PairingRecord.self, from: $0) }),
              let current = try secret(.deviceSecret)
        else {
            throw DeviceSessionError.notPaired
        }
        if let pending = try secret(.pendingSecret) {
            do {
                let data = try await request(record, pending, path: path, method: method, body: body)
                try promote(pending)
                return data
            } catch APIError.unauthorized {
                // The server never got it (or the phone is unpaired, which the current secret will show).
            }
        }
        let next = try secret(.pendingSecret) ?? newPending()
        do {
            return try await request(record, current, proposing: next, path: path, method: method, body: body)
        } catch APIError.unauthorized {
            throw DeviceSessionError.unpaired
        } catch APIError.status(409) {
            throw DeviceSessionError.conflict
        }
    }

    private func request(
        _ record: PairingRecord,
        _ secret: DeviceSecret,
        proposing next: DeviceSecret? = nil,
        path: String,
        method: String,
        body: Data?
    ) async throws -> Data {
        let client = APIClient(
            baseURL: record.server.url,
            authorizer: BearerAuthorizer(credential: secret.credential(deviceId: record.deviceId)),
            session: session
        )
        let headers = next.map { [Self.nextSecretHeader: Base64URL.encode($0.hash)] } ?? [:]
        return try await client.send(path, method: method, body: body, headers: headers)
    }

    private func secret(_ slot: CredentialSlot) throws -> DeviceSecret? {
        try store.read(slot).flatMap(DeviceSecret.init(bytes:))
    }

    private func newPending() throws -> DeviceSecret {
        let next = DeviceSecret.random()
        try store.save(next.bytes, in: .pendingSecret)
        return next
    }

    /// The current secret is written before the pending one goes, so a crash in between only repeats this.
    private func promote(_ pending: DeviceSecret) throws {
        try store.save(pending.bytes, in: .deviceSecret)
        try store.delete(.pendingSecret)
    }
}
