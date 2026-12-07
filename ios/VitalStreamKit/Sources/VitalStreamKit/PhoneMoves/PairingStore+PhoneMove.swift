import Foundation

public extension PairingStore {
    /// The move to phone keys for `record`, through this pairing's device session and stored manifest pin.
    func phoneMoveFlow(record: PairingRecord) -> PhoneMoveFlow {
        PhoneMoveFlow(device: deviceSession, gate: ManifestGate(store: credentials, device: deviceSession), record: record)
    }

    /// The re-approval of API keys and webhooks for the account this pairing's pin names; nil before a pin exists.
    func credentialReapproval(record: PairingRecord) throws -> CredentialReapproval? {
        let gate = ManifestGate(store: credentials, device: deviceSession)
        return try gate.pinnedUserId(for: record).map { CredentialReapproval(device: deviceSession, userId: $0) }
    }
}
