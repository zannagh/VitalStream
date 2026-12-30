import Foundation

/// Every request made with the device credential, one at a time, with the two-phase secret rotation (N4):
///
/// * The next secret is stored as pending **before** its hash is first sent along with a request made with the current
///   secret. There is only one pending secret until it is promoted, so retries send the same hash.
/// * The pending secret is presented only after the server acknowledged the proposal with a 2xx. Its first use
///   promotes it, so from then on it is always tried first.
/// * The current secret is used again only when the server **refused** the pending one: a 401, or a 429 with
///   `WWW-Authenticate`. Any other 429 comes after the server accepted (and promoted) the pending secret; the old one
///   is then retired, and presenting it after the server's grace period would unpair the phone.
public actor DeviceSession {
    static let nextSecretHeader = "VitalStream-Next-Secret-Hash"

    let store: any CredentialStore
    private let session: URLSession
    /// Runs when the server accepts no secret of this phone any more, before the caller hears `unpaired`.
    private let onUnpaired: (@Sendable (PairingRecord) async -> Void)?
    private var tail: Task<Void, Never>?

    public init(
        store: any CredentialStore, session: URLSession = APISession.make(),
        onUnpaired: (@Sendable (PairingRecord) async -> Void)? = nil
    ) {
        self.store = store
        self.session = session
        self.onUnpaired = onUnpaired
    }

    /// Sends one request; requests queue up so rotation steps never interleave.
    @discardableResult
    public func send(_ path: String, method: String, body: Data? = nil) async throws -> Data {
        try await send(path, method: method, body: body, atItsTurn: {})
    }

    @discardableResult
    public func send(
        _ path: String, method: String, body: Data?, atItsTurn: @escaping @Sendable () async throws -> Void
    ) async throws -> Data {
        try await enqueue(DeviceRequest(path: path, method: method, body: body), atItsTurn: atItsTurn)
    }

    /// As `send`, but an endpoint's own refusal (a 409 with a reason) is thrown as `DeviceEndpointRefusal`.
    public func sendReadingRefusal(_ path: String, method: String, body: Data?) async throws -> Data {
        try await enqueue(DeviceRequest(path: path, method: method, body: body, readsRefusal: true), atItsTurn: {})
    }

    public func sendReadingRefusal(
        _ path: String, method: String, body: Data?, atItsTurn: @escaping @Sendable () async throws -> Void
    ) async throws -> Data {
        try await enqueue(DeviceRequest(path: path, method: method, body: body, readsRefusal: true), atItsTurn: atItsTurn)
    }

    func send(_ request: DeviceRequest, atItsTurn: @escaping @Sendable () async throws -> Void) async throws -> Data {
        try await enqueue(request, atItsTurn: atItsTurn)
    }

    private func enqueue(_ request: DeviceRequest, atItsTurn: @escaping @Sendable () async throws -> Void) async throws -> Data {
        try Task.checkCancellation()
        let previous = tail
        let task = Task {
            await previous?.value
            try Task.checkCancellation()
            try await atItsTurn()
            return try await self.perform(request, atItsTurn: atItsTurn)
        }
        tail = Task { _ = await task.result }
        // The request runs in a task of its own so that requests queue; a cancelled caller cancels it, so a request
        // that has not started does not start.
        return try await withTaskCancellationHandler {
            try await task.value
        } onCancel: {
            task.cancel()
        }
    }

    private func perform(
        _ request: DeviceRequest, atItsTurn: @Sendable () async throws -> Void
    ) async throws -> Data {
        guard let record = try store.read(.pairing).map({ try JSONDecoder().decode(PairingRecord.self, from: $0) }),
              request.pairing == nil || request.pairing == record,
              let current = try secret(.deviceSecret)
        else {
            throw DeviceSessionError.notPaired
        }
        if let pending = try acknowledgedPending() {
            let client = client(record, pending)
            let (data, http) = try await client.response(request.path, method: request.method, body: request.body)
            if !Self.refusesCredential(http) {
                try Self.throwEndpointRefusal(request, data, http)
                try await client.check(http)
                try ensureStillPaired(record)
                try promote(pending)
                return data
            }
            // The refused attempt took time: whether the request may still go is asked again.
            try await atItsTurn()
        }
        return try await propose(request, with: current, record: record)
    }

    /// Sends with the current secret and proposes the next one.
    private func propose(
        _ request: DeviceRequest,
        with current: DeviceSecret,
        record: PairingRecord
    ) async throws -> Data {
        let next = try secret(.pendingSecret) ?? newPending()
        let client = client(record, current)
        do {
            let (data, http) = try await client.response(
                request.path,
                method: request.method,
                body: request.body,
                headers: [Self.nextSecretHeader: Base64URL.encode(next.hash)]
            )
            try Self.throwEndpointRefusal(request, data, http)
            try await client.check(http)
            // An unpairing during the request must not get its secrets written back.
            try ensureStillPaired(record)
            // If this cannot be stored, the same proposal is simply made again.
            try? store.save(next.hash, in: .pendingAcknowledged)
            return data
        } catch APIError.unauthorized {
            await onUnpaired?(record)
            throw DeviceSessionError.unpaired
        } catch APIError.status(409) {
            throw DeviceSessionError.conflict
        }
    }

    private static func throwEndpointRefusal(_ request: DeviceRequest, _ data: Data, _ http: HTTPURLResponse) throws {
        if request.readsRefusal, let refusal = DeviceEndpointRefusal.read(data, http) {
            throw refusal
        }
    }

    /// Whether the server did not accept the secret at all (and so did not promote it). Its refusals say how to
    /// authenticate; a 429 for an accepted request does not.
    private static func refusesCredential(_ http: HTTPURLResponse) -> Bool {
        http.statusCode == 401
            || (http.statusCode == 429 && http.value(forHTTPHeaderField: "WWW-Authenticate") != nil)
    }

    private func client(_ record: PairingRecord, _ secret: DeviceSecret) -> APIClient {
        APIClient(
            baseURL: record.server.url,
            authorizer: BearerAuthorizer(credential: secret.credential(deviceId: record.deviceId)),
            session: session,
            allowsMobileData: { DeviceNetworkAccess.allowsMobileData }
        )
    }

    /// The pairing this request began with is still the stored one. Checked after the round trip, before anything is
    /// saved, so a wipe that ran meanwhile is not undone.
    private func ensureStillPaired(_ record: PairingRecord) throws {
        guard let stored = try store.read(.pairing).flatMap({ try? JSONDecoder().decode(PairingRecord.self, from: $0) }),
              stored.deviceId == record.deviceId
        else {
            throw DeviceSessionError.notPaired
        }
    }

    private func secret(_ slot: CredentialSlot) throws -> DeviceSecret? {
        try store.read(slot).flatMap(DeviceSecret.init(bytes:))
    }

    /// The acknowledgement names the secret's hash, so one left over from an earlier secret never counts.
    private func acknowledgedPending() throws -> DeviceSecret? {
        guard let pending = try secret(.pendingSecret), try store.read(.pendingAcknowledged) == pending.hash else {
            return nil
        }
        return pending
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
        try store.delete(.pendingAcknowledged)
    }
}
