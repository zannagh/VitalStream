import CryptoKit
import Foundation

extension PhoneRecoveryFlow {
    private struct ServedManifest: Decodable {
        let manifest: Data?
        let queueSigningKey: Data
    }

    /// The ordinary pairing of the recovery device `record` once its slot's confirmed manifest names it as the account's
    /// phone, after a recovery or a handoff; nil until then (`settle`). It names the account and pins the queue-signing key
    /// of the recovery QR.
    func pairing(after record: PairingRecord, in slots: FilePhoneManifestSlots, now: Date) async throws -> PairingRecord? {
        let userId: UUID
        if let account = record.accountId {
            userId = account
        } else {
            userId = try await accountId()
        }
        guard try await settle(userId, phoneId: record.deviceId, in: slots, now: now) else {
            return nil
        }
        guard record.queueSigningKeyFingerprint.isEmpty else {
            return record.recovered(account: userId, queueSigningKeyFingerprint: record.queueSigningKeyFingerprint)
        }
        return try await servedKeyFingerprint(userId, in: slots).map {
            record.recovered(account: userId, queueSigningKeyFingerprint: $0)
        }
    }

    /// Earlier versions did not keep the QR's queue-signing key. Such a phone pins the one the server names now, once, and
    /// only beside the very manifest this phone signed and confirmed; nil otherwise. This is weaker than the QR, which comes
    /// through the owner's browser and whose words the owner sees: it trusts this phone's own connection once. Someone in
    /// the middle of it then could pin their key, and the real server's sync would stop with `queueSigningKeyChanged`. They
    /// could not write: a write also needs the signature of a client this phone granted. Accepted for those phones only.
    private func servedKeyFingerprint(_ userId: UUID, in slots: FilePhoneManifestSlots) async throws -> Data? {
        let path = PhoneSetupPaths.manifest(challenge: NoServerManifest.challenge())
        let served = try JSONDecoder().decode(ServedManifest.self, from: try await device.send(path, method: "GET", body: nil))
        let confirmed = try slots.update(userId) { slot -> Data? in
            guard case .confirmed(let pin) = slot.base else {
                return nil
            }
            return pin.manifestHash
        }
        guard let manifest = served.manifest, let confirmed,
              ConstantTime.equals(Data(SHA256.hash(data: manifest)), confirmed),
              PublicKeyRules.isAcceptableEd25519(served.queueSigningKey)
        else {
            return nil
        }
        return try Fingerprint.of(served.queueSigningKey, role: .queueSigning)
    }
}
