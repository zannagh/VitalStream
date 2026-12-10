import Foundation

/// A recovery device the server added: its pairing record with the key and secret the app made for it. Nothing is
/// stored until `store(in:)`, which the pairing store calls only while the person is still on that step.
public struct RecoveryDeviceEnrolment: Sendable {
    public let record: PairingRecord
    let deviceKey: Data
    let secret: DeviceSecret

    /// Replaces whatever pairing was stored with this recovery device. A failure leaves no half of it behind.
    public func store(in credentials: any CredentialStore) throws {
        do {
            try credentials.wipe()
            try credentials.save(deviceKey, in: .deviceKey)
            try credentials.save(secret.bytes, in: .deviceSecret)
            try credentials.save(try JSONEncoder().encode(record), in: .pairing)
        } catch {
            try? credentials.wipe()
            throw error
        }
    }
}
