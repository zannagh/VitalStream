import Foundation

public extension PairingStore {
    /// The move to phone keys for `record`, through this pairing's device session and stored manifest pin.
    func phoneMoveFlow(record: PairingRecord) -> PhoneMoveFlow {
        PhoneMoveFlow(device: deviceSession, gate: ManifestGate(store: credentials, device: deviceSession), record: record)
    }

    /// The re-approval of API keys and webhooks for the account this pairing's pin names; nil before a pin exists.
    /// A new recovery kit for the account whose keys this phone holds; nil while it holds none.
    func kitRenewal(record: PairingRecord) throws -> PhoneKitRenewal? {
        let gate = ManifestGate(store: credentials, device: deviceSession)
        return try gate.pinnedUserId(for: record).map { PhoneKitRenewal(device: deviceSession, userId: $0) }
    }

    /// The account's passkeys, as the pinned phone sees and removes them, and the account they belong to; nil while this
    /// phone holds no keys.
    func passkeyControl(record: PairingRecord) throws -> (control: PasskeyControl, userId: UUID)? {
        let gate = ManifestGate(store: credentials, device: deviceSession)
        return try gate.pinnedUserId(for: record).map { (PasskeyControl(device: deviceSession), $0) }
    }

    func credentialReapproval(record: PairingRecord) throws -> CredentialReapproval? {
        let gate = ManifestGate(store: credentials, device: deviceSession)
        return try gate.pinnedUserId(for: record).map { CredentialReapproval(device: deviceSession, userId: $0) }
    }
}
