import Foundation

/// Proof that the server holds no manifest for an account: the only way to start a slot for a new account, or to start
/// one again after a reset. A phone that lost its folder must not sign a second genesis for an account that already has
/// manifests.
///
/// No HTTP status is proof: 409 also answers a device-secret conflict on any sync request. Only the server's signed
/// "no manifest" answer of `GET /sync/v1/phone-manifest?challenge=…` is: `manifest` null, the queue-signing key whose
/// fingerprint the phone pinned at pairing, and that key's `NoManifestStatement` for this account and the phone's own
/// challenge, within five minutes of the phone's clock.
struct NoServerManifest: Equatable, Sendable {
    private struct Answer: Decodable {
        let issuedAtMs: Int64
        let signature: Data
        let queueSigningKey: Data

        enum CodingKeys: String, CodingKey {
            case manifest, issuedAtMs, signature, queueSigningKey
        }

        init(from decoder: Decoder) throws {
            let container = try decoder.container(keyedBy: CodingKeys.self)
            // The key must be there and null: an answer that leaves it out proves nothing.
            guard container.contains(.manifest), try container.decodeNil(forKey: .manifest) else {
                throw PhoneManifestSigningError.newAccountUnproven
            }
            issuedAtMs = try container.decode(Int64.self, forKey: .issuedAtMs)
            signature = try container.decode(Data.self, forKey: .signature)
            queueSigningKey = try container.decode(Data.self, forKey: .queueSigningKey)
        }
    }

    let userId: UUID
    /// The server's time when it signed the answer, for the signing time of the genesis.
    let serverTime: Date?

    private init(userId: UUID, serverTime: Date?) {
        self.userId = userId
        self.serverTime = serverTime
    }

    /// A fresh challenge to send as `?challenge=` (base64url, no padding), kept until the answer is checked.
    static func challenge() -> Data {
        Data((0..<NoManifestStatement.challengeSize).map { _ in UInt8.random(in: .min ... .max) })
    }

    /// Checks the body of `GET /sync/v1/phone-manifest` for `userId` and the `challenge` this phone sent. The caller takes
    /// `userId` from the pin it holds, and the queue-signing key's fingerprint comes from `pairing`, the record of this
    /// phone's pairing: never from the server. Throws `newAccountUnproven` for anything else: a manifest, another account,
    /// another challenge, another queue-signing key than the pinned one, a bad signature, or a time more than five minutes
    /// from `now`.
    init(answer: Data, challenge: Data, userId: UUID, pairing: PairingRecord, now: Date) throws {
        guard let wire = try? JSONDecoder().decode(Answer.self, from: answer),
              let fingerprint = try? Fingerprint.of(wire.queueSigningKey, role: .queueSigning),
              ConstantTime.equals(fingerprint, pairing.queueSigningKeyFingerprint),
              NoManifestStatement.isValid(
                  wire.signature, queueSigningKey: wire.queueSigningKey, userId: userId, issuedAtMs: wire.issuedAtMs,
                  challenge: challenge, now: now)
        else {
            throw PhoneManifestSigningError.newAccountUnproven
        }
        self.init(userId: userId, serverTime: Date(timeIntervalSince1970: Double(wire.issuedAtMs) / 1000))
    }

    #if DEBUG
    /// For tests only; not built into a release app.
    init(testingOnly userId: UUID) {
        self.init(userId: userId, serverTime: nil)
    }
    #endif
}
