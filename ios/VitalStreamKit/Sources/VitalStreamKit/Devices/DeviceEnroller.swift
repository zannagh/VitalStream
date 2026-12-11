import CryptoKit
import Foundation

/// `POST /sync/v1/devices`. The key, the secret and the code are stored before anything is sent, and a retry with the
/// same code reuses them: after a lost answer the server then recognises the phone and names the same device.
public struct DeviceEnroller: Sendable {
    private struct Request: Encodable {
        let code: String
        let model: String
        let osVersion: String
        let publicKey: Data
        let secretHash: Data
    }

    private struct Answer: Decodable {
        let deviceId: UUID
    }

    private let store: any CredentialStore
    private let session: URLSession
    private let now: @Sendable () -> Date

    public init(store: any CredentialStore, session: URLSession, now: @escaping @Sendable () -> Date = { Date() }) {
        self.store = store
        self.session = session
        self.now = now
    }

    public func enroll(_ offer: PairingOffer, as device: DeviceDescription) async throws(EnrollmentError) -> PairingRecord {
        let request = try prepare(offer.code, device: device)
        let answer = try await send(request, to: offer.server, path: "sync/v1/devices")
        return try keep(PairingRecord(
            server: offer.server,
            deviceId: answer,
            identityKeyFingerprint: offer.identityKeyFingerprint,
            queueSigningKeyFingerprint: offer.queueSigningKeyFingerprint,
            pairedAt: now()
        ))
    }

    /// `POST /sync/v1/setup/enrol`: the account's first phone, with the setup QR's code. The same body and the same
    /// retry as a pairing; the phone pins only the queue-signing key, and the record names the account and waits for
    /// the setup (`PhoneSetupFlow`).
    public func enroll(_ offer: PhoneSetupOffer, as device: DeviceDescription) async throws(EnrollmentError) -> PairingRecord {
        let request = try prepare(offer.codeText, device: device)
        let answer = try await send(request, to: offer.server, path: PhoneSetupPaths.enrol)
        return try keep(PairingRecord(
            server: offer.server,
            deviceId: answer,
            identityKeyFingerprint: Data(),
            queueSigningKeyFingerprint: offer.queueSigningKeyFingerprint,
            pairedAt: now(),
            accountId: offer.accountId,
            awaitsSetup: true
        ))
    }

    /// `POST /sync/v1/recovery/enrol`: this app becomes the recovery device of the account the recovery QR names. The
    /// same body and retry as a pairing; like every recovery device it pins no server key (`PairingRecord.isRecoveryDevice`):
    /// the recovery seal and the kit vouch for what it reads.
    public func enrollRecovery(_ offer: PhoneSetupOffer, as device: DeviceDescription) async throws(EnrollmentError) -> PairingRecord {
        let request = try prepare(offer.codeText, device: device)
        let answer = try await send(request, to: offer.server, path: "sync/v1/recovery/enrol")
        return try keep(PairingRecord(
            server: offer.server, deviceId: answer, identityKeyFingerprint: Data(), queueSigningKeyFingerprint: Data(),
            pairedAt: now()))
    }

    private func keep(_ record: PairingRecord) throws(EnrollmentError) -> PairingRecord {
        do {
            try store.save(try JSONEncoder().encode(record), in: .pairing)
        } catch {
            throw .answerNotStored
        }
        try? store.delete(.enrollment)
        return record
    }

    private func prepare(_ code: String, device: DeviceDescription) throws(EnrollmentError) -> Request {
        do {
            let (key, secret) = try reusable(for: code) ?? create(for: code)
            return Request(
                code: code,
                model: device.model,
                osVersion: device.osVersion,
                publicKey: key.publicKey.rawRepresentation,
                secretHash: secret.hash
            )
        } catch {
            throw .storage
        }
    }

    private func reusable(for code: String) throws -> (Curve25519.KeyAgreement.PrivateKey, DeviceSecret)? {
        guard try store.read(.enrollment) == Data(code.utf8),
              let keyBytes = try store.read(.deviceKey),
              let secret = try store.read(.deviceSecret).flatMap(DeviceSecret.init(bytes:))
        else {
            return nil
        }
        return (try Curve25519.KeyAgreement.PrivateKey(rawRepresentation: keyBytes), secret)
    }

    private func create(for code: String) throws -> (Curve25519.KeyAgreement.PrivateKey, DeviceSecret) {
        try store.wipe()
        let key = Curve25519.KeyAgreement.PrivateKey()
        let secret = DeviceSecret.random()
        try store.save(key.rawRepresentation, in: .deviceKey)
        try store.save(secret.bytes, in: .deviceSecret)
        // Last: it vouches that the two above belong to this code.
        try store.save(Data(code.utf8), in: .enrollment)
        return (key, secret)
    }

    private func send(_ request: Request, to server: ServerAddress, path: String) async throws(EnrollmentError) -> UUID {
        let client = APIClient(baseURL: server.url, session: session)
        do {
            let answer: Answer = try await client.post(path, body: request)
            return answer.deviceId
        } catch APIError.status(403) {
            try? store.wipe()
            throw .codeRefused
        } catch APIError.status(409) {
            try? store.wipe()
            throw .tooManyDevices
        } catch APIError.retryLater {
            throw .rateLimited
        } catch {
            throw .unreachable
        }
    }
}
