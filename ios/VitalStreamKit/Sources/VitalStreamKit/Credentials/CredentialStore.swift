import Foundation

/// Where the pairing's secrets and pins are kept: one value per slot.
public protocol CredentialStore: Sendable {
    /// The value, or nil when there is none. Throws when the store cannot be read (for example before the first
    /// unlock), which must never be taken for "not paired".
    func read(_ slot: CredentialSlot) throws -> Data?

    /// Replaces the value without a moment where neither the old nor the new one is stored.
    func save(_ value: Data, in slot: CredentialSlot) throws

    func delete(_ slot: CredentialSlot) throws

    /// Called by `wipe` once the pairing is gone: remove what else was kept for it outside this store.
    func didWipe()
}

extension CredentialStore {
    public func didWipe() {}

    /// Deletes everything. The pairing record goes first, so a half-finished wipe never looks paired.
    public func wipe() throws {
        let order: [CredentialSlot] = [.pairing, .manifestPin, .enrollment, .pendingAcknowledged, .pendingSecret, .deviceSecret, .deviceKey]
        for slot in order {
            try delete(slot)
            if slot == .pairing {
                didWipe()
            }
        }
    }
}
