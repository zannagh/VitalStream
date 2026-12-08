import Foundation

/// A finished pairing: the server, this device's id there, and the pinned fingerprints of the identity key and the
/// queue-signing key, against which every manifest is checked from the first one on.
public struct PairingRecord: Equatable, Sendable, Codable {
    public let server: ServerAddress
    public let deviceId: UUID
    public let identityKeyFingerprint: Data
    public let queueSigningKeyFingerprint: Data
    public let pairedAt: Date

    /// A recovery device pins no server key (`AccountLogin.addRecoveryDevice`): its fingerprints stay empty.
    public var isRecoveryDevice: Bool {
        identityKeyFingerprint.isEmpty && queueSigningKeyFingerprint.isEmpty
    }

    public init(
        server: ServerAddress,
        deviceId: UUID,
        identityKeyFingerprint: Data,
        queueSigningKeyFingerprint: Data,
        pairedAt: Date
    ) {
        self.server = server
        self.deviceId = deviceId
        self.identityKeyFingerprint = identityKeyFingerprint
        self.queueSigningKeyFingerprint = queueSigningKeyFingerprint
        self.pairedAt = pairedAt
    }
}
