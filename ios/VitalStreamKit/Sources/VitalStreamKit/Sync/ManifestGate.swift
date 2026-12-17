import Foundation

/// Which account this phone syncs for. Every account is keyed by its phone (the server serves no manifest of its own), so
/// the account is the one the pairing record names; a phone paired the old way and later moved has no such name and
/// relies on the pin it stored then.
public struct ManifestGate: Sendable {
    private let store: any CredentialStore

    public init(store: any CredentialStore) {
        self.store = store
    }

    /// The account the stored pin names, without asking the server. A phone set up with phone keys pins no server
    /// manifest: its account is the one its setup named.
    func pinnedUserId(for record: PairingRecord) throws -> UUID? {
        try storedPin(for: record)?.userId ?? record.accountId
    }

    /// A pin that cannot be read or decoded stops the sync: it must never look like a first use.
    private func storedPin(for record: PairingRecord) throws -> ManifestPin? {
        do {
            guard let data = try store.read(.manifestPin) else {
                return nil
            }
            let stored = try JSONDecoder().decode(StoredManifestPin.self, from: data)
            return stored.deviceId == record.deviceId ? stored.pin : nil
        } catch {
            throw SyncStop.storageUnavailable
        }
    }
}
