import Foundation

/// Slots as sealed files, one per account, in a folder that is excluded from backups.
///
/// `update` holds an exclusive `flock` on the account's lock file, so a second caller, also in another process (an app
/// extension), waits and then reads the stored result. A changed slot is sealed and written to a temporary file, flushed
/// to the drive, then renamed over the old one: a crash leaves the old slot or the new one, never part of one. An
/// unchanged slot is not written. A missing file throws `noSlot` and a file that cannot be opened `slotUnreadable`: neither
/// looks like a new account, and a new account needs the server's word (`NoServerManifest`).
struct FilePhoneManifestSlots: PhoneManifestSlots {
    let folder: URL
    private let sealer: PhoneSlotSealer
    private let syncFolder: @Sendable (URL) throws -> Void

    init(folder: URL, sealer: PhoneSlotSealer, syncFolder: @escaping @Sendable (URL) throws -> Void = SlotFiles.syncFolder) throws {
        try Self.prepare(folder)
        try SlotFiles.sweep(folder)
        self.folder = folder
        self.sealer = sealer
        self.syncFolder = syncFolder
    }

    /// The store on this phone: slots sealed to its Secure Enclave key, whose key file lives in `folder` too
    /// (`PhoneSlotSealer.secureEnclave(slotFolder:protectedDataAvailable:nowMs:)`).
    /// The folder is made and left out of backups before anything, the key file too, is written into it.
    static func onThisPhone(
        folder: URL, protectedDataAvailable: Bool, now: SlotKeyMoment = .now()
    ) throws -> FilePhoneManifestSlots {
        try prepare(folder)
        let sealer = try PhoneSlotSealer.secureEnclave(
            slotFolder: folder, protectedDataAvailable: protectedDataAvailable, now: now)
        return try FilePhoneManifestSlots(folder: folder, sealer: sealer)
    }

    /// Makes the folder and marks it excluded from backups.
    static func prepare(_ folder: URL) throws {
        var values = URLResourceValues()
        values.isExcludedFromBackup = true
        var marked = folder
        do {
            try FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)
            try marked.setResourceValues(values)
        } catch {
            throw PhoneManifestSigningError.slotStoreUnavailable
        }
    }

    /// Starts the signing state of a new account, which the server says has no manifest.
    func createNewAccount(_ proof: NoServerManifest) throws {
        try start(proof.userId, base: .newAccount)
    }

    /// After the keys moved to a new phone: the account's slot is set aside as `<slot>.<ms>-<id>.archived` (kept, never read
    /// again by the store). A missing slot is fine.
    func archive(_ userId: UUID, nowMs: Int64) throws {
        try locked(userId) {
            let current = file(userId)
            guard FileManager.default.fileExists(atPath: current.path) else {
                return
            }
            let archived = folder.appendingPathComponent("\(name(userId)).\(nowMs)-\(UUID().uuidString.lowercased()).archived")
            guard rename(current.path, archived.path) == 0 else {
                throw PhoneManifestSigningError.slotStoreUnavailable
            }
            try syncFolder(folder)
        }
    }

    /// After a reset: the account's slot, readable or not, is set aside as `<slot>.<ms>-<id>.archived` (kept, never read
    /// again by the store) and a new account's slot takes its place. Only with the server's signed "no manifest" and the
    /// owner's fresh "yes, this account was reset"; a missing slot is simply started. A crash between the two steps leaves
    /// no slot, and the same call starts it.
    func startAgainAfterReset(_ proof: NoServerManifest, confirmed: OwnerResetConfirmation, nowMs: Int64) throws {
        guard confirmed.covers(proof.userId, nowMs: nowMs) else {
            throw PhoneManifestSigningError.resetUnconfirmed
        }
        try locked(proof.userId) {
            let current = file(proof.userId)
            if FileManager.default.fileExists(atPath: current.path) {
                let archived = folder.appendingPathComponent("\(name(proof.userId)).\(nowMs)-\(UUID().uuidString.lowercased()).archived")
                guard rename(current.path, archived.path) == 0 else {
                    throw PhoneManifestSigningError.slotStoreUnavailable
                }
            }
            // The write below flushes the folder, the rename with it.
            try store(PhoneManifestSlot(base: .newAccount), proof.userId)
        }
    }

    /// Starts the signing state of an account the server holds manifests for: server-made keys or a confirmed pin. A new
    /// account needs `createNewAccount`. Throws `slotExists` if the account has a slot, readable or not.
    func create(_ userId: UUID, base: PhoneManifestBase) throws {
        guard base != .newAccount else {
            throw PhoneManifestSigningError.newAccountUnproven
        }
        try start(userId, base: base)
    }

    /// The account's slot on `base`: made when there is none, else as `startAgain`.
    func start(_ userId: UUID, base: PhoneManifestBase, keeping keeps: (PhoneManifestSlot) throws -> Bool) throws {
        do {
            try create(userId, base: base)
        } catch PhoneManifestSigningError.slotExists {
            try startAgain(userId, base: base, keeping: keeps)
        }
    }

    /// Leaves the account's slot when `keeps` accepts it. Otherwise a new one on `base` takes its place and the old one
    /// is archived first, so at every moment there is a slot, and nothing it held is lost.
    func startAgain(_ userId: UUID, base: PhoneManifestBase, keeping keeps: (PhoneManifestSlot) throws -> Bool) throws {
        try locked(userId) {
            let stored = try load(userId)
            guard try !keeps(stored) else {
                return
            }
            guard base != .newAccount || stored.base == .newAccount else {
                throw PhoneManifestSigningError.newAccountUnproven
            }
            try SlotFiles.keepArchived(folder, name(userId))
            try store(PhoneManifestSlot(base: base), userId)
        }
    }

    /// Drops the manifests that wait in the account's slot, which is archived with them first.
    func dropWaiting(_ userId: UUID) throws {
        try locked(userId) {
            let stored = try load(userId)
            guard !stored.unconfirmed.isEmpty else {
                return
            }
            try SlotFiles.keepArchived(folder, name(userId))
            try store(PhoneManifestSlot(base: stored.base), userId)
        }
    }

    /// The recoveries set aside in this folder, sealed with the slot key too.
    func parked(willChange: @escaping @Sendable () throws -> Void = {}) -> ParkedRecoveries {
        ParkedRecoveries(folder: folder, sealer: sealer, willChange: willChange)
    }

    /// The account whose slot makes `device` its phone, for a pairing of an earlier version that names none.
    func account(naming device: UUID) throws -> UUID? {
        try SlotFiles.names(folder).filter { $0.hasSuffix(".slot") }.compactMap { UUID(uuidString: String($0.dropLast(5))) }
            .first { userId in
                (try? update(userId) { try RecoveryLeaveCase.names(device, $0) }) ?? false
            }
    }

    /// The account's archived slots; nil for one that does not open.
    func archived(_ userId: UUID) throws -> [PhoneManifestSlot?] {
        try archivedByName(userId).map(\.slot)
    }

    func archivedByName(_ userId: UUID) throws -> [(name: String, slot: PhoneManifestSlot?)] {
        try locked(userId) {
            try SlotFiles.archivedNames(folder, name(userId)).map {
                ($0, try slot(sealed: try SlotFiles.read(folder.appendingPathComponent($0)), userId))
            }
        }
    }

    // A key agreement that fails for now, and a file that cannot be read now, are thrown: try again later.
    private func slot(sealed: Data?, _ userId: UUID) throws -> PhoneManifestSlot? {
        do {
            return try sealed.map { try PhoneManifestSlotCodec.decode(try sealer.open($0, context: try context(userId))) }
        } catch PhoneManifestSigningError.slotUnreadable, is VS1Error {
            return nil
        }
    }

    private func start(_ userId: UUID, base: PhoneManifestBase) throws {
        try locked(userId) {
            guard !FileManager.default.fileExists(atPath: file(userId).path) else {
                throw PhoneManifestSigningError.slotExists
            }
            try store(PhoneManifestSlot(base: base), userId)
        }
    }

    func update<Result>(_ userId: UUID, _ body: (inout PhoneManifestSlot) throws -> Result) throws -> Result {
        try locked(userId) {
            let stored = try load(userId)
            var slot = stored
            let result = try body(&slot)
            guard slot.base != .newAccount || stored.base == .newAccount else {
                throw PhoneManifestSigningError.newAccountUnproven
            }
            if slot != stored {
                try store(slot, userId)
            } else {
                // A write before may have failed only to flush the folder: what is returned now must be on the drive.
                do {
                    try syncFolder(folder)
                } catch {
                    throw PhoneManifestSigningError.writtenNotFlushed
                }
            }
            return result
        }
    }

    func file(_ userId: UUID) -> URL {
        folder.appendingPathComponent(name(userId))
    }

    private func load(_ userId: UUID) throws -> PhoneManifestSlot {
        guard FileManager.default.fileExists(atPath: file(userId).path) else {
            throw PhoneManifestSigningError.noSlot
        }
        let sealed = try Data(contentsOf: file(userId))
        let plain = try sealer.open(sealed, context: try context(userId))
        let slot = try PhoneManifestSlotCodec.decode(plain)
        guard try PhoneManifestSlotCodec.encode(slot) == plain else {
            throw VS1Error.malformedEncoding
        }
        return slot
    }

    private func store(_ slot: PhoneManifestSlot, _ userId: UUID) throws {
        let sealed = try sealer.seal(try PhoneManifestSlotCodec.encode(slot), context: try context(userId))
        try SlotFiles.write(sealed, folder, name(userId), exclusive: false, syncFolder: syncFolder)
    }

    /// The account the file belongs to, so a file renamed to another account does not open.
    private func context(_ userId: UUID) throws -> Data {
        try CanonWriter.encode { writer in
            try writer.addASCII("VS1")
            try writer.addASCII("phone-slot")
            try writer.add(userId)
        }
    }

    private func locked<Result>(_ userId: UUID, _ body: () throws -> Result) throws -> Result {
        try SlotFiles.locked(folder, name(userId), body)
    }

    private func name(_ userId: UUID) -> String {
        "\(userId.uuidString.lowercased()).slot"
    }
}
