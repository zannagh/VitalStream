import CryptoKit
import Foundation

extension AccountLogin {
    private struct RecoveryDeviceRequest: Encodable {
        let publicKey: Data
        let secretHash: Data
        let model: String
        let osVersion: String
    }

    private struct RecoveryDeviceAnswer: Decodable {
        let deviceId: UUID
    }

    /// Makes this app the recovery device of a phone-keyed account, within ten minutes of a passkey sign-in
    /// (`POST /account/recovery-device`). The device key and secret are stored first, as at pairing. A recovery device
    /// pins no server key: the recovery seal and the kit vouch for what it reads, so the record's fingerprints stay empty.
    public func addRecoveryDevice(
        store: any CredentialStore, as device: DeviceDescription, now: Date = Date()
    ) async throws -> PairingRecord {
        try store.wipe()
        let key = Curve25519.KeyAgreement.PrivateKey()
        let secret = DeviceSecret.random()
        try store.save(key.rawRepresentation, in: .deviceKey)
        try store.save(secret.bytes, in: .deviceSecret)
        let (data, answer) = try await post(
            "account/recovery-device",
            body: RecoveryDeviceRequest(
                publicKey: key.publicKey.rawRepresentation, secretHash: secret.hash, model: device.model,
                osVersion: device.osVersion))
        guard answer.statusCode == 200, let added = try? JSONDecoder().decode(RecoveryDeviceAnswer.self, from: data) else {
            try? store.wipe()
            throw Self.recoveryDeviceRefusal(answer.statusCode)
        }
        let record = PairingRecord(
            server: server, deviceId: added.deviceId, identityKeyFingerprint: Data(), queueSigningKeyFingerprint: Data(),
            pairedAt: now)
        try store.save(try JSONEncoder().encode(record), in: .pairing)
        return record
    }

    static func recoveryDeviceRefusal(_ status: Int) -> LoginError {
        switch status {
        case 401, 403: .sessionEnded
        case 404: .keysNotOnAPhone
        case 409: .recoveryDeviceInUse
        default: refusal(status, conflict: .recoveryDeviceInUse)
        }
    }
}
