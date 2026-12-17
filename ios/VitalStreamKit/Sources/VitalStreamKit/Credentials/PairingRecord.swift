import Foundation

/// A finished pairing: the server, this device's id there, the account (for a phone set up with phone keys), and the pinned
/// fingerprint of the queue-signing key, which the server must name at every sync. A phone paired the old way also holds
/// the identity key's fingerprint, which nothing checks any more.
public struct PairingRecord: Equatable, Sendable, Codable {
    public let server: ServerAddress
    public let deviceId: UUID
    public let identityKeyFingerprint: Data
    public let queueSigningKeyFingerprint: Data
    public let pairedAt: Date
    /// For a phone set up with phone keys (`PairingStore.confirmSetup`): the account its setup QR named. Such a phone
    /// never pins a server manifest; its own slot holds the account's keys.
    public let accountId: UUID?
    /// True from the setup's enrolment until the server stored the phone's first manifest (`PhoneSetupFlow`).
    public let awaitsSetup: Bool?

    /// Whether the setup still has to make and send the account's first manifest.
    public var isSettingUp: Bool {
        awaitsSetup == true
    }

    /// A recovery device pins no server key (`DeviceEnroller.enrollRecovery`): its fingerprints stay empty.
    public var isRecoveryDevice: Bool {
        identityKeyFingerprint.isEmpty && queueSigningKeyFingerprint.isEmpty
    }

    public init(
        server: ServerAddress,
        deviceId: UUID,
        identityKeyFingerprint: Data,
        queueSigningKeyFingerprint: Data,
        pairedAt: Date,
        accountId: UUID? = nil,
        awaitsSetup: Bool? = nil
    ) {
        self.server = server
        self.deviceId = deviceId
        self.identityKeyFingerprint = identityKeyFingerprint
        self.queueSigningKeyFingerprint = queueSigningKeyFingerprint
        self.pairedAt = pairedAt
        self.accountId = accountId
        self.awaitsSetup = awaitsSetup
    }

    /// The same pairing once the setup is done.
    func setupDone() -> PairingRecord {
        PairingRecord(
            server: server, deviceId: deviceId, identityKeyFingerprint: identityKeyFingerprint,
            queueSigningKeyFingerprint: queueSigningKeyFingerprint, pairedAt: pairedAt, accountId: accountId)
    }
}
