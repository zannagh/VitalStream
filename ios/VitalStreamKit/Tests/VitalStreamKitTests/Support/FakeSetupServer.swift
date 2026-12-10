import CryptoKit
import Foundation
@testable import VitalStreamKit

/// A server for the setup after the enrolment: `GET /sync/v1/phone-manifest` answers its signed "no manifest" for the
/// phone's challenge until a genesis is stored, then that genesis; `POST /sync/v1/setup/complete` checks the genesis as
/// the server does (first use, change 1, epoch and counter 1) and stores it. `reply` decides what the completion answers.
final class FakeSetupServer: DeviceRequesting {
    enum Reply {
        /// Stored and answered.
        case stored
        /// Stored, but the answer is lost.
        case lost
        /// Not stored, and the request fails.
        case failed
    }

    static let now = Date(timeIntervalSince1970: 1_800_000_000)

    let userId = UUID()
    let deviceId = UUID()
    let queueSigning = Curve25519.Signing.PrivateKey()
    let reply = Locked(Reply.stored)
    /// The bodies of every completion, also the failed ones.
    let completions = Locked([Data]())
    let stored = Locked<Data?>(nil)
    let paths = Locked([String]())

    /// The pairing the setup's enrolment left: the account, the device and the queue-signing key pinned, no identity key.
    var record: PairingRecord {
        get throws {
            PairingRecord(
                server: ServerAddress("https://vitalstream.test")!, deviceId: deviceId, identityKeyFingerprint: Data(),
                queueSigningKeyFingerprint: try Fingerprint.of(queueSigning.publicKey.rawRepresentation, role: .queueSigning),
                pairedAt: Self.now, accountId: userId, awaitsSetup: true)
        }
    }

    func send(_ path: String, method: String, body: Data?) async throws -> Data {
        paths.withLock { $0.append(path) }
        let manifestPath = "sync/v1/phone-manifest?challenge="
        if path.hasPrefix(manifestPath), method == "GET" {
            guard let challenge = Base64URL.decode(String(path.dropFirst(manifestPath.count))) else {
                throw APIError.status(400)
            }
            return try manifest(challenge: challenge)
        }
        if path == "sync/v1/setup/complete", method == "POST" {
            return try complete(body ?? Data())
        }
        throw APIError.status(404)
    }

    private func manifest(challenge: Data) throws -> Data {
        let issuedAtMs = Int64(Self.now.timeIntervalSince1970 * 1000)
        let key = queueSigning.publicKey.rawRepresentation.base64EncodedString()
        if let genesis = stored.withLock({ $0 }) {
            return try JSONSerialization.data(withJSONObject: [
                "manifest": genesis.base64EncodedString(), "issuedAtMs": issuedAtMs, "signature": "", "queueSigningKey": key,
            ])
        }
        let message = try NoManifestStatement.message(userId: userId, issuedAtMs: issuedAtMs, challenge: challenge)
        return try JSONSerialization.data(withJSONObject: [
            "manifest": NSNull(), "issuedAtMs": issuedAtMs,
            "signature": try queueSigning.signature(for: message).base64EncodedString(), "queueSigningKey": key,
        ])
    }

    private func complete(_ body: Data) throws -> Data {
        completions.withLock { $0.append(body) }
        let reply = reply.withLock { $0 }
        guard reply != .failed else {
            throw URLError(.networkConnectionLost)
        }
        guard let fields = try JSONSerialization.jsonObject(with: body) as? [String: Any],
              let genesis = Data(base64Encoded: fields["manifest"] as? String ?? "")
        else {
            throw APIError.status(400)
        }
        let parsed = try SignedPhoneManifest(parsing: genesis).manifest
        let firstUse = PhoneManifestFirstUse(
            userId: userId, identityFingerprint: try Fingerprint.of(parsed.identityKey, role: .phoneIdentity),
            minKeyEpoch: 1, minCounter: 1)
        _ = try PhoneManifestVerifier.verifyFirstUse(genesis, firstUse, now: Self.now)
        guard parsed.change == .genesis, parsed.counter == 1, parsed.keyEpoch == 1, stored.withLock({ $0 }) == nil else {
            throw APIError.status(409)
        }
        stored.withLock { $0 = genesis }
        guard reply == .stored else {
            throw URLError(.networkConnectionLost)
        }
        return Data("{}".utf8)
    }
}
