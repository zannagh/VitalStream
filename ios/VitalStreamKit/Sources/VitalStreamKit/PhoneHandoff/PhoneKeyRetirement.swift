import Foundation

/// The old phone after a move between phones. Once the server answers that this phone is unpaired, its slot is archived
/// (kept as `.archived`, never read again). If this phone handed its key over itself (the marker written after the handoff),
/// that unpairing counts as the move, though this phone cannot tell it from one on the web meanwhile: then RK's file, the identity, group and history keys and the Secure Enclave key are deleted
/// too, and so are the keys of this account's recoveries that were set aside here, so a phone passed on with its passcode
/// reads no history. Without the marker (unpaired on the web, say) the keys stay,
/// and only the kit recovers them elsewhere. Only keys up to the epoch
/// that was handed over are deleted: an abandoned handoff never costs the keys this phone gets later. A marker of an earlier
/// version names no epoch and deletes nothing.
enum PhoneKeyRetirement {
    private static let suffix = ".handed-over"
    /// The marker's name once the server said this phone is unpaired: the keys are to be deleted, and until all are every
    /// launch goes on. A new name rather than new content, as a rename needs no free storage.
    private static let dueSuffix = ".handed-over-due"

    static func markHandedOver(_ userId: UUID, keyEpoch: Int64, folder: URL) throws {
        try write(HandedOverMarker(keyEpoch: keyEpoch), userId, folder)
    }

    /// Archives the account's slot, then `deleteHandedOver`. A slot that could not be archived holds no keys, so that alone
    /// is reported only when there was nothing to delete.
    static func retire(
        _ userId: UUID, slots: FilePhoneManifestSlots, willChange: @escaping @Sendable () throws -> Void = {},
        markDue: (UUID, URL) throws -> Void = PhoneKeyRetirement.markDue
    ) throws {
        let archived = Result { try slots.archive(userId, nowMs: Int64(Date().timeIntervalSince1970 * 1000)) }
        let deleted = try deleteHandedOver(userId, folder: slots.folder, markDue: markDue) { slots.parked(willChange: willChange) }
        if !deleted {
            try archived.get()
        }
    }

    /// Deletes the keys this phone handed over; false when it handed none over. Throws when something could not be deleted:
    /// the marker then is due and `finishDue` goes on at the next launch. A marker that cannot be made due keeps no key: they
    /// are deleted all the same, and if that fails it is tried again after it (`isDue` says whether it worked).
    @discardableResult
    static func deleteHandedOver(
        _ userId: UUID, folder: URL, markDue: (UUID, URL) throws -> Void = PhoneKeyRetirement.markDue,
        parked: () throws -> ParkedRecoveries
    ) throws -> Bool {
        let found = try [name(userId), dueName(userId)].first { try SlotFiles.exists(folder.appendingPathComponent($0)) }
        guard let found else {
            return false
        }
        guard let marker = try read(found, folder) else {
            try removeMarker(userId, folder: folder)
            return false
        }
        let isDue = (try? markDue(userId, folder)) != nil
        do {
            try delete(userId, marker, folder, parked)
        } catch {
            if !isDue {
                try? markDue(userId, folder)
            }
            throw error
        }
        return true
    }

    /// Whether the next launch deletes the account's keys here.
    static func isDue(_ userId: UUID, in folder: URL) -> Bool {
        (try? due(in: folder).contains { $0.userId == userId }) ?? false
    }

    static func markDue(_ userId: UUID, _ folder: URL) throws {
        let marker = folder.appendingPathComponent(name(userId))
        guard try SlotFiles.exists(marker) else {
            return
        }
        guard rename(marker.path, folder.appendingPathComponent(dueName(userId)).path) == 0 else {
            throw POSIXError(POSIXErrorCode(rawValue: errno) ?? .EIO)
        }
        try SlotFiles.syncFolder(folder)
    }

    /// The accounts whose keys still have to be deleted here.
    static func due(in folder: URL) throws -> [(userId: UUID, marker: HandedOverMarker)] {
        guard try SlotFiles.exists(folder) else {
            return []
        }
        return try SlotFiles.names(folder).filter { $0.hasSuffix(dueSuffix) }.compactMap { name in
            guard let userId = UUID(uuidString: String(name.dropLast(dueSuffix.count))),
                  let marker = try read(name, folder)
            else {
                return nil
            }
            return (userId, marker)
        }
    }

    /// At launch: goes on with deletions that failed.
    static func finishDue(slots: FilePhoneManifestSlots) throws {
        try SlotFiles.forEach(try due(in: slots.folder)) { userId, marker in
            try delete(userId, marker, slots.folder) { slots.parked() }
        }
    }

    /// Drops the note of a handover that no sign-out followed. One that is due stays: the server had signed this phone out.
    static func forgetHandover(_ userId: UUID, folder: URL) throws {
        try SlotFiles.remove(folder, name(userId))
    }

    /// Whether a noted handover covers the account's keys here, so that a sign-out deletes them.
    static func covers(_ userId: UUID, in folder: URL) throws -> Bool {
        guard let keys = try SlotFiles.read(folder.appendingPathComponent(PhoneRootKeyStore.fileName(userId))),
              let keyEpoch = PhoneKeyFile.keyEpoch(of: keys)
        else {
            return false
        }
        return try [name(userId), dueName(userId)].contains { marker in
            guard try SlotFiles.exists(folder.appendingPathComponent(marker)) else {
                return false
            }
            return try read(marker, folder).map { $0.keyEpoch >= keyEpoch } ?? false
        }
    }

    static func removeMarker(_ userId: UUID, folder: URL) throws {
        try SlotFiles.remove(folder, name(userId))
        try SlotFiles.remove(folder, dueName(userId))
    }

    // What fails for the parked files, also a key store that does not open, does not keep the others.
    private static func delete(
        _ userId: UUID, _ marker: HandedOverMarker, _ folder: URL, _ parked: () throws -> ParkedRecoveries
    ) throws {
        let setAside = Result { () throws -> Void in
            if try !ParkedRecoveries.ids(folder).isEmpty {
                try parked().deleteAll(of: userId, upTo: marker.keyEpoch)
            }
        }
        try PhoneRootKeyStore.forget(userId: userId, upTo: marker.keyEpoch, in: folder)
        try setAside.get()
        try removeMarker(userId, folder: folder)
    }

    // Nil for one of an earlier version, an empty file; one that cannot be read now throws.
    private static func read(_ name: String, _ folder: URL) throws -> HandedOverMarker? {
        let data = try Data(contentsOf: folder.appendingPathComponent(name))
        return try? JSONDecoder().decode(HandedOverMarker.self, from: data)
    }

    private static func write(_ marker: HandedOverMarker, _ userId: UUID, _ folder: URL) throws {
        try SlotFiles.locked(folder, name(userId)) {
            try SlotFiles.write(try JSONEncoder().encode(marker), folder, name(userId), exclusive: false)
        }
    }

    private static func name(_ userId: UUID) -> String {
        userId.uuidString.lowercased() + suffix
    }

    private static func dueName(_ userId: UUID) -> String {
        userId.uuidString.lowercased() + dueSuffix
    }
}
