import Foundation

/// What leaving a recovery means, decided on this iPhone alone when the owner taps: never by a server's answer, and only
/// for the account the recovery QR named.
public enum RecoveryLeaveCase: Equatable, Sendable {
    /// Nothing went to the server and this iPhone holds no keys of the account: leaving is harmless.
    case nothingSent
    /// The server may have accepted a change of keys, so this iPhone may hold the account's only keys. Also whenever that
    /// cannot be ruled out.
    case possiblySent
    /// The key store cannot be used at the moment (a locked iPhone): neither can be said, try again.
    case unavailable

    /// "Nothing sent" needs a proof: neither a slot nor a key file, or a readable slot with nothing waiting whose confirmed
    /// manifest names another phone. An archived slot must not name this phone either: it was replaced, not answered.
    static func decide(
        _ record: PairingRecord, protectedDataAvailable: Bool, slots: () throws -> FilePhoneManifestSlots
    ) -> RecoveryLeaveCase {
        guard protectedDataAvailable else {
            return .unavailable
        }
        guard let userId = record.accountId else {
            return .possiblySent
        }
        do {
            let store = try slots()
            for archived in try store.archived(userId) {
                guard let archived, try !names(record.deviceId, archived) else {
                    return .possiblySent
                }
            }
            guard try SlotFiles.exists(store.file(userId)) else {
                let keys = store.folder.appendingPathComponent(PhoneRootKeyStore.fileName(userId))
                return try SlotFiles.exists(keys) ? .possiblySent : .nothingSent
            }
            let slot = try store.update(userId) { $0 }
            guard case .confirmed = slot.base, slot.unconfirmed.isEmpty, try !names(record.deviceId, slot) else {
                return .possiblySent
            }
            return .nothingSent
        } catch PhoneManifestSigningError.slotKeyUnavailable, PhoneManifestSigningError.slotStoreUnavailable {
            return .unavailable
        } catch {
            return .possiblySent
        }
    }

    // Whether the slot's confirmed manifest, or one that waited in it, makes `device` the account's phone.
    private static func names(_ device: UUID, _ slot: PhoneManifestSlot) throws -> Bool {
        if case .confirmed(let pin) = slot.base, pin.phone.phoneId == device {
            return true
        }
        return try slot.unconfirmed.contains {
            try SignedPhoneManifest(parsing: $0).manifest.phones.contains { $0.phoneId == device }
        }
    }
}
