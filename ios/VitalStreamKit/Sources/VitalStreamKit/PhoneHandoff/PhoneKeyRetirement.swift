import Foundation

/// The old phone after a move between phones. Once the server answers that this phone is unpaired, its slot is archived
/// (kept as `.archived`, never read again). If this phone handed its key over itself (the marker written after the handoff),
/// that unpairing is the move: then RK's file, the identity, group and history keys and the Secure Enclave key are deleted
/// too, and so are the keys of this account's recoveries that were set aside here, so a phone passed on with its passcode
/// reads no history. Without the marker (unpaired on the web, say) the keys stay,
/// and only the kit recovers them elsewhere.
enum PhoneKeyRetirement {
    static func markHandedOver(_ userId: UUID, folder: URL) throws {
        try SlotFiles.write(Data(), folder, marker(userId), exclusive: false)
    }

    static func retire(_ userId: UUID, slots: FilePhoneManifestSlots, keyStore: PhoneRootKeyStore, folder: URL) throws {
        try slots.archive(userId, nowMs: Int64(Date().timeIntervalSince1970 * 1000))
        let markerFile = folder.appendingPathComponent(marker(userId))
        guard FileManager.default.fileExists(atPath: markerFile.path) else {
            return
        }
        slots.parked().deleteAll(of: userId)
        try keyStore.forget(userId: userId)
        unlink(markerFile.path)
    }

    private static func marker(_ userId: UUID) -> String {
        "\(userId.uuidString.lowercased()).handed-over"
    }
}
