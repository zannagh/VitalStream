import Foundation

/// The file that holds the slot key's wrapped form. It is written once and never replaced: replacing it would make every
/// slot on the phone unreadable for good.
enum PhoneSlotKeyFile {
    /// The key file's bytes, made by `make` and written only when there is no file, under the file's lock.
    static func loadOrCreate(_ url: URL, make: () throws -> Data) throws -> Data {
        let folder = url.deletingLastPathComponent()
        return try SlotFiles.locked(folder, url.lastPathComponent) {
            if let stored = try SlotFiles.read(url) {
                return stored
            }
            let made = try make()
            try writeNew(made, to: url)
            return made
        }
    }

    /// Writes a new key file. Throws if one exists, and leaves its bytes as they were.
    static func writeNew(_ data: Data, to url: URL) throws {
        try SlotFiles.write(data, url.deletingLastPathComponent(), url.lastPathComponent, exclusive: true)
    }
}
