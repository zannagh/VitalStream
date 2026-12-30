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

    static func markHandedOver(_ userId: UUID, keyEpoch: Int64, folder: URL) throws {
        try write(HandedOverMarker(keyEpoch: keyEpoch), userId, folder)
    }

    /// Throws when something could not be deleted; the marker then stays and `finishDue` goes on at the next launch.
    static func retire(_ userId: UUID, slots: FilePhoneManifestSlots, willChange: @escaping @Sendable () throws -> Void = {}) throws {
        try slots.archive(userId, nowMs: Int64(Date().timeIntervalSince1970 * 1000))
        guard try SlotFiles.exists(slots.folder.appendingPathComponent(name(userId))) else {
            return
        }
        guard var marker = try read(name(userId), slots.folder) else {
            try removeMarker(userId, folder: slots.folder)
            return
        }
        marker.isDue = true
        try write(marker, userId, slots.folder)
        try delete(userId, marker, slots.parked(willChange: willChange))
    }

    /// The accounts whose keys still have to be deleted here.
    static func due(in folder: URL) throws -> [(userId: UUID, marker: HandedOverMarker)] {
        guard try SlotFiles.exists(folder) else {
            return []
        }
        return try SlotFiles.names(folder).filter { $0.hasSuffix(suffix) }.compactMap { name in
            guard let userId = UUID(uuidString: String(name.dropLast(suffix.count))),
                  let marker = try read(name, folder), marker.isDue
            else {
                return nil
            }
            return (userId, marker)
        }
    }

    /// At launch: goes on with deletions that failed.
    static func finishDue(slots: FilePhoneManifestSlots) throws {
        for (userId, marker) in try due(in: slots.folder) {
            try delete(userId, marker, slots.parked())
        }
    }

    static func removeMarker(_ userId: UUID, folder: URL) throws {
        try SlotFiles.remove(folder, name(userId))
    }

    // What fails for the parked files does not keep the others.
    private static func delete(_ userId: UUID, _ marker: HandedOverMarker, _ parked: ParkedRecoveries) throws {
        let setAside = Result { try parked.deleteAll(of: userId, upTo: marker.keyEpoch) }
        try PhoneRootKeyStore.forget(userId: userId, upTo: marker.keyEpoch, in: parked.folder)
        try setAside.get()
        try removeMarker(userId, folder: parked.folder)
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
}
