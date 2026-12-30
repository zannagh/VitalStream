import Foundation

/// File steps the slot store and its key file share: a lock per file, whole writes, and removing what a crash left.
///
/// A file `name` has its lock in `name.lock` and its temporary files in `.name~<uuid>.tmp`, so a temporary file is only
/// removed while its owner's lock is held.
enum SlotFiles {
    /// Runs `body` while holding an exclusive `flock` on `name`'s lock file; another process waits.
    /// A lock file that cannot be opened, as in a folder still locked before the first unlock, throws
    /// `slotStoreUnavailable`.
    static func locked<Result>(_ folder: URL, _ name: String, _ body: () throws -> Result) throws -> Result {
        let descriptor = open(folder.appendingPathComponent("\(name).lock").path, O_RDWR | O_CREAT | O_CLOEXEC, 0o600)
        guard descriptor >= 0 else {
            throw PhoneManifestSigningError.slotStoreUnavailable
        }
        defer {
            close(descriptor)
        }
        while flock(descriptor, LOCK_EX) != 0 {
            guard errno == EINTR else {
                throw PhoneManifestSigningError.slotStoreUnavailable
            }
        }
        defer {
            flock(descriptor, LOCK_UN)
        }
        return try body()
    }

    /// Writes `data` to a temporary file, flushes it to the drive, then moves it to `name`: replacing the file, or, when
    /// `exclusive`, only if there is none (else `EEXIST`, and the old bytes stay). Then flushes the folder; if only that
    /// fails, the file is in place and `writtenNotFlushed` says so. Call it under `name`'s lock.
    static func write(
        _ data: Data, _ folder: URL, _ name: String, exclusive: Bool, syncFolder: (URL) throws -> Void = SlotFiles.syncFolder
    ) throws {
        let temporary = folder.appendingPathComponent(".\(name)~\(UUID().uuidString).tmp")
        defer {
            unlink(temporary.path)
        }
        let descriptor = open(temporary.path, O_WRONLY | O_CREAT | O_EXCL | O_CLOEXEC, 0o600)
        guard descriptor >= 0 else {
            throw posixError()
        }
        defer {
            close(descriptor)
        }
        try protect(temporary)
        try writeAll(data, descriptor)
        try fullSync(descriptor)
        let target = folder.appendingPathComponent(name).path
        guard (exclusive ? link(temporary.path, target) : rename(temporary.path, target)) == 0 else {
            throw posixError()
        }
        do {
            try syncFolder(folder)
        } catch {
            throw PhoneManifestSigningError.writtenNotFlushed
        }
    }

    static let archivedSuffix = ".archived"

    /// The archived copies of the file `name`.
    static func archivedNames(_ folder: URL, _ name: String) throws -> [String] {
        try names(folder).filter { $0.hasPrefix("\(name).") && $0.hasSuffix(archivedSuffix) }.sorted()
    }

    /// Keeps the file `name` as `<name>.<ms>-<id>.archived` too, before a new file is written over it: the old bytes then
    /// have a name at every moment. A missing file is fine. Call it under `name`'s lock.
    static func keepArchived(_ folder: URL, _ name: String, now: Date = Date()) throws {
        let current = folder.appendingPathComponent(name)
        guard try exists(current) else {
            return
        }
        let nowMs = Int64(now.timeIntervalSince1970 * 1000)
        let archived = folder.appendingPathComponent("\(name).\(nowMs)-\(UUID().uuidString.lowercased())\(archivedSuffix)")
        guard link(current.path, archived.path) == 0 else {
            throw posixError()
        }
        try syncFolder(folder)
    }

    /// Deletes the file `name` and flushes the folder. A missing file is fine.
    static func remove(_ folder: URL, _ name: String) throws {
        guard unlink(folder.appendingPathComponent(name).path) == 0 || errno == ENOENT else {
            throw posixError()
        }
        try syncFolder(folder)
    }

    /// Runs `body` for every item, also after one failed; then throws the first error.
    static func forEach<Item>(_ items: [Item], _ body: (Item) throws -> Void) throws {
        var first: (any Error)?
        for item in items {
            do {
                try body(item)
            } catch {
                first = first ?? error
            }
        }
        if let first {
            throw first
        }
    }

    /// Whether the file is there. Only "no such file" counts as no; anything else that keeps it from being seen throws
    /// `slotStoreUnavailable`.
    static func exists(_ url: URL) throws -> Bool {
        var status = stat()
        guard lstat(url.path, &status) != 0 else {
            return true
        }
        guard errno == ENOENT else {
            throw PhoneManifestSigningError.slotStoreUnavailable
        }
        return false
    }

    /// The names of the folder's files.
    static func names(_ folder: URL) throws -> [String] {
        guard let names = try? FileManager.default.contentsOfDirectory(atPath: folder.path) else {
            throw PhoneManifestSigningError.slotStoreUnavailable
        }
        return names
    }

    /// Removes temporary files a crash left, each under its owner's lock.
    static func sweep(_ folder: URL) throws {
        for name in try names(folder) where name.hasPrefix(".") && name.hasSuffix(".tmp") {
            guard let owner = name.dropFirst().split(separator: "~").first, !owner.isEmpty else {
                continue
            }
            try locked(folder, String(owner)) {
                _ = unlink(folder.appendingPathComponent(name).path)
            }
        }
    }

    /// The file's bytes, or nil when it does not exist. Any other failure, such as a file still locked before the first
    /// unlock, throws `slotKeyUnavailable`: try again later.
    static func read(_ url: URL) throws -> Data? {
        let descriptor = open(url.path, O_RDONLY | O_CLOEXEC)
        guard descriptor >= 0 else {
            if errno == ENOENT {
                return nil
            }
            throw PhoneManifestSigningError.slotKeyUnavailable
        }
        let handle = FileHandle(fileDescriptor: descriptor, closeOnDealloc: true)
        guard let data = try? handle.readToEnd() else {
            throw PhoneManifestSigningError.slotKeyUnavailable
        }
        return data
    }

    private static func writeAll(_ data: Data, _ descriptor: Int32) throws {
        try data.withUnsafeBytes { buffer in
            var offset = 0
            while offset < buffer.count {
                let written = Foundation.write(descriptor, buffer.baseAddress! + offset, buffer.count - offset)
                guard written >= 0 || errno == EINTR else {
                    throw posixError()
                }
                offset += max(written, 0)
            }
        }
    }

    /// `F_FULLFSYNC` also flushes the drive's cache; where the file system does not offer it, `fsync`.
    private static func fullSync(_ descriptor: Int32) throws {
        guard fcntl(descriptor, F_FULLFSYNC) == 0 || fsync(descriptor) == 0 else {
            throw posixError()
        }
    }

    static func syncFolder(_ folder: URL) throws {
        let descriptor = open(folder.path, O_RDONLY | O_CLOEXEC)
        guard descriptor >= 0 else {
            throw posixError()
        }
        defer {
            close(descriptor)
        }
        try fullSync(descriptor)
    }

    private static func protect(_ url: URL) throws {
        #if os(iOS)
        try FileManager.default.setAttributes([.protectionKey: FileProtectionType.completeUntilFirstUserAuthentication], ofItemAtPath: url.path)
        #endif
    }

    private static func posixError() -> Error {
        POSIXError(POSIXErrorCode(rawValue: errno) ?? .EIO)
    }
}
