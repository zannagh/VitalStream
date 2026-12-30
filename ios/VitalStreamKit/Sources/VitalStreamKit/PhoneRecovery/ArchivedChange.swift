import CryptoKit
import Foundation

/// A signed change that waits in an archived slot: cancelled or replaced on this phone, yet the server may have carried it
/// out. If it names it as the account's head, the slot and the keys it needs become the active ones again.
struct ArchivedChange {
    let signed: Data
    let userId: UUID
    private let identityKey: Data
    private let slotName: String

    /// The changes in the account's archived slots that make `phoneId` its phone and are newer than the manifest the active
    /// slot confirmed: an older one would be a step back, whatever the server names.
    static func all(_ userId: UUID, phoneId: UUID, in store: FilePhoneManifestSlots) throws -> [ArchivedChange] {
        let confirmed = try store.update(userId) { slot -> Int64? in
            guard case .confirmed(let pin) = slot.base else {
                return nil
            }
            return pin.counter
        }
        guard let confirmed else {
            return []
        }
        return try store.archivedByName(userId).compactMap { name, slot in
            guard let signed = slot?.unconfirmed.last else {
                return nil
            }
            let manifest = try SignedPhoneManifest(parsing: signed).manifest
            guard manifest.counter > confirmed, manifest.phones.contains(where: { $0.phoneId == phoneId }) else {
                return nil
            }
            return ArchivedChange(signed: signed, userId: userId, identityKey: manifest.identityKey, slotName: name)
        }
    }

    /// Puts the keys back, then the slot; what is active is archived first. False, with nothing changed, when this phone
    /// does not hold the change's keys.
    func activate(in store: FilePhoneManifestSlots, willChange: () throws -> Void = {}) throws -> Bool {
        let keys = PhoneRootKeyStore.fileName(userId)
        let found = try SlotFiles.locked(store.folder, keys) {
            for name in [keys] + (try SlotFiles.archivedNames(store.folder, keys)) where try holdsKeys(name, store.folder) {
                try Self.replace(keys, with: name, in: store.folder, willChange)
                return true
            }
            return false
        }
        guard found else {
            return false
        }
        let slot = store.file(userId).lastPathComponent
        try SlotFiles.locked(store.folder, slot) {
            try Self.replace(slot, with: slotName, in: store.folder, willChange)
        }
        return true
    }

    private func holdsKeys(_ name: String, _ folder: URL) throws -> Bool {
        guard let data = try SlotFiles.read(folder.appendingPathComponent(name)),
              let file = try? JSONDecoder().decode(PhoneKeyFile.self, from: data)
        else {
            return false
        }
        return file.seals.contains { $0.target == KeySealContext.identityTarget && $0.publicKey == identityKey }
    }

    private static func replace(
        _ active: String, with name: String, in folder: URL, _ willChange: () throws -> Void
    ) throws {
        guard name != active, let bytes = try SlotFiles.read(folder.appendingPathComponent(name)) else {
            return
        }
        try willChange()
        try SlotFiles.keepArchived(folder, active)
        try willChange()
        try SlotFiles.write(bytes, folder, active, exclusive: false)
    }
}
