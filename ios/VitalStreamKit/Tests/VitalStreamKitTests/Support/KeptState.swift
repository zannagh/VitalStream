import Foundation
@testable import VitalStreamKit

/// Everything a phone keeps at one moment, as a crash then would leave it: the slot folder's files and the credentials.
struct KeptState: Equatable, Sendable {
    let files: [String: Data]
    let credentials: [CredentialSlot: Data]

    /// Lock files say nothing and are left out.
    static func read(_ folder: URL, _ store: InMemoryCredentialStore) throws -> KeptState {
        var files: [String: Data] = [:]
        for name in try FileManager.default.contentsOfDirectory(atPath: folder.path) where !name.hasSuffix(".lock") {
            files[name] = try Data(contentsOf: folder.appendingPathComponent(name))
        }
        return KeptState(files: files, credentials: store.values)
    }

    /// Puts the phone back to this moment.
    func restore(_ folder: URL, _ store: InMemoryCredentialStore) throws {
        for name in try FileManager.default.contentsOfDirectory(atPath: folder.path) {
            try FileManager.default.removeItem(at: folder.appendingPathComponent(name))
        }
        for (name, bytes) in files {
            try bytes.write(to: folder.appendingPathComponent(name))
        }
        store.replace(credentials)
    }
}
