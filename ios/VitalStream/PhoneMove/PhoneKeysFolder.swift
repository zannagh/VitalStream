import Foundation

/// Where this iPhone keeps the account's keys.
enum PhoneKeysFolder {
    /// The account's slot, RK and its Secure Enclave key, outside backups. No fallback: a folder the system may empty
    /// would lose the keys.
    static func url() throws -> URL {
        guard let base = try? FileManager.default.url(
            for: .applicationSupportDirectory, in: .userDomainMask, appropriateFor: nil, create: true)
        else {
            throw PhoneMoveFolderError.unavailable
        }
        return base.appendingPathComponent("PhoneKeys", isDirectory: true)
    }
}
