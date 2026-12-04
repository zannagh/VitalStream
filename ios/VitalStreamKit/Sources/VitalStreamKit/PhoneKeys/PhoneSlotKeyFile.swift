import Foundation

/// The file that holds the slot key's wrapped form. It is written once and never replaced: replacing it would make every
/// slot on the phone unreadable for good.
enum PhoneSlotKeyFile {
    /// The key file's bytes, made by `make` and written only when there is no file, under the file's lock. The new file is
    /// linked in place, never over an existing one. A folder that could not be flushed afterwards still holds the key.
    static func loadOrCreate(_ url: URL, make: () throws -> Data) throws -> Data {
        let folder = url.deletingLastPathComponent()
        return try SlotFiles.locked(folder, url.lastPathComponent) {
            if let stored = try SlotFiles.read(url) {
                return stored
            }
            let made = try make()
            do {
                try SlotFiles.write(made, folder, url.lastPathComponent, exclusive: true)
            } catch PhoneManifestSigningError.writtenNotFlushed {
                // The key is in place; only the folder's flush failed.
            }
            return made
        }
    }
}
