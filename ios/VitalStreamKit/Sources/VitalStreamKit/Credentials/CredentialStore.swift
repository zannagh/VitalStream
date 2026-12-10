import Foundation

/// Keeps the pairing's secrets and pins, one value per slot.
public protocol CredentialStore: Sendable {
    /// The slot's value, or nil when it holds none. A store that cannot be read (before the first unlock, say) throws:
    /// that must never pass for "not paired".
    func read(_ slot: CredentialSlot) throws -> Data?

    /// Stores `value` so that at every moment either the old or the new value can be read.
    func save(_ value: Data, in slot: CredentialSlot) throws

    func delete(_ slot: CredentialSlot) throws

    /// Told by `wipe` as soon as the pairing record is gone, to remove what the pairing kept elsewhere.
    func didWipe()
}

extension CredentialStore {
    public func didWipe() {}

    /// Removes every slot a pairing uses. The pairing record goes first, so a wipe that stops halfway never leaves
    /// something that looks paired. The install marker stays.
    public func wipe() throws {
        try delete(.pairing)
        didWipe()
        for slot in [CredentialSlot.manifestPin, .enrollment, .pendingAcknowledged, .pendingSecret, .deviceSecret, .deviceKey] {
            try delete(slot)
        }
    }
}
