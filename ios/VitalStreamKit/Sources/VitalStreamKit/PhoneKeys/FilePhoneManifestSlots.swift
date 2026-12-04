import Foundation

/// Slots as sealed files, one per account, in a folder that is excluded from backups.
///
/// `update` holds an exclusive `flock` on the account's lock file, so a second caller, also in another process (an app
/// extension), waits and then reads the stored result. A changed slot is sealed and written to a temporary file, synced,
/// then renamed over the old one: a crash leaves the old slot or the new one, never part of one. An unchanged slot is not
/// written. A missing file throws `noSlot` and a file that cannot be opened `slotUnreadable`: neither looks like a new
/// account.
struct FilePhoneManifestSlots: PhoneManifestSlots {
    let folder: URL
    private let sealer: PhoneSlotSealer

    init(folder: URL, sealer: PhoneSlotSealer) throws {
        try FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)
        var values = URLResourceValues()
        values.isExcludedFromBackup = true
        var marked = folder
        try marked.setResourceValues(values)
        self.folder = folder
        self.sealer = sealer
    }

    /// Starts the signing state of an account. Throws `slotExists` if it has one, readable or not.
    func create(_ userId: UUID, base: PhoneManifestBase) throws {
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
            if slot != stored {
                try store(slot, userId)
            }
            return result
        }
    }

    func file(_ userId: UUID) -> URL {
        folder.appendingPathComponent("\(userId.uuidString.lowercased()).slot")
    }

    private func load(_ userId: UUID) throws -> PhoneManifestSlot {
        guard FileManager.default.fileExists(atPath: file(userId).path) else {
            throw PhoneManifestSigningError.noSlot
        }
        let sealed = try Data(contentsOf: file(userId))
        let plain = try sealer.open(sealed, context: try context(userId))
        guard let slot = try? PhoneManifestSlotCodec.decode(plain) else {
            throw PhoneManifestSigningError.slotUnreadable
        }
        return slot
    }

    private func store(_ slot: PhoneManifestSlot, _ userId: UUID) throws {
        let sealed = try sealer.seal(try PhoneManifestSlotCodec.encode(slot), context: try context(userId))
        let temporary = folder.appendingPathComponent(".\(UUID().uuidString).tmp")
        defer {
            try? FileManager.default.removeItem(at: temporary)
        }
        #if os(iOS)
        try sealed.write(to: temporary, options: [.withoutOverwriting, .completeFileProtectionUntilFirstUserAuthentication])
        #else
        try sealed.write(to: temporary, options: [.withoutOverwriting])
        #endif
        let handle = try FileHandle(forWritingTo: temporary)
        try handle.synchronize()
        try handle.close()
        guard rename(temporary.path, file(userId).path) == 0 else {
            throw CocoaError(.fileWriteUnknown)
        }
        let directory = open(folder.path, O_RDONLY | O_CLOEXEC)
        if directory >= 0 {
            fsync(directory)
            close(directory)
        }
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
        let path = folder.appendingPathComponent("\(userId.uuidString.lowercased()).lock").path
        let descriptor = open(path, O_RDWR | O_CREAT | O_CLOEXEC, 0o600)
        guard descriptor >= 0 else {
            throw CocoaError(.fileWriteUnknown)
        }
        defer {
            close(descriptor)
        }
        while flock(descriptor, LOCK_EX) != 0 {
            guard errno == EINTR else {
                throw CocoaError(.fileLocking)
            }
        }
        defer {
            flock(descriptor, LOCK_UN)
        }
        return try body()
    }
}
