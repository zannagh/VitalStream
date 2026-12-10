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
    /// (`POST /account/recovery-device`). Nothing is stored here: the caller stores the answer
    /// (`RecoveryDeviceEnrolment.store(in:)`) only if it still wants it, so a pairing made meanwhile is never overwritten.
    /// A recovery device pins no server key: the recovery seal and the kit vouch for what it reads, so the record's
    /// fingerprints stay empty.
    public func addRecoveryDevice(as device: DeviceDescription, now: Date = Date()) async throws -> RecoveryDeviceEnrolment {
        let key = Curve25519.KeyAgreement.PrivateKey()
        let secret = DeviceSecret.random()
        let (data, answer) = try await post(
            "account/recovery-device",
            body: RecoveryDeviceRequest(
                publicKey: key.publicKey.rawRepresentation, secretHash: secret.hash, model: device.model,
                osVersion: device.osVersion))
        guard answer.statusCode == 200, let added = try? JSONDecoder().decode(RecoveryDeviceAnswer.self, from: data) else {
            throw Self.recoveryDeviceRefusal(answer.statusCode)
        }
        let record = PairingRecord(
            server: server, deviceId: added.deviceId, identityKeyFingerprint: Data(), queueSigningKeyFingerprint: Data(),
            pairedAt: now)
        return RecoveryDeviceEnrolment(record: record, deviceKey: key.rawRepresentation, secret: secret)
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
