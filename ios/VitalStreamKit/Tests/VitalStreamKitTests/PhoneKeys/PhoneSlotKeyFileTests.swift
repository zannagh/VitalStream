import CryptoKit
import Foundation

import Testing
@testable import VitalStreamKit

/// The slot key's file is written once and never replaced, a read that fails for now is not a missing key, and leftovers
/// of a crash are removed. Plain bytes in a temporary folder: never the Secure Enclave or the Keychain.
final class PhoneSlotKeyFileTests {
    private struct Busy: Error, Equatable {}

    private let folder = SlotFolder()

    deinit {
        folder.remove()
    }

    private var keyFile: URL {
        folder.url.appendingPathComponent("slot.key")
    }

    @Test func theKeyFileIsWrittenOnceAndNeverReplaced() throws {
        _ = try folder.store()
        #expect(try PhoneSlotKeyFile.loadOrCreate(keyFile) { Data([1, 2, 3]) } == Data([1, 2, 3]))
        #expect(throws: POSIXError(.EEXIST)) { try SlotFiles.write(Data([4]), self.folder.url, "slot.key", exclusive: true) }
        #expect(try Data(contentsOf: keyFile) == Data([1, 2, 3]))
        #expect(try PhoneSlotKeyFile.loadOrCreate(keyFile) { Data([9]) } == Data([1, 2, 3]))
    }

    /// A key file that cannot be read now, as before the first unlock: an error to retry, no new key, the file unchanged.
    @Test func anUnreadableKeyFileIsNotAMissingOne() throws {
        _ = try folder.store()
        _ = try PhoneSlotKeyFile.loadOrCreate(keyFile) { Data([1, 2, 3]) }
        try FileManager.default.setAttributes([.posixPermissions: 0], ofItemAtPath: keyFile.path)
        defer {
            try? FileManager.default.setAttributes([.posixPermissions: 0o600], ofItemAtPath: keyFile.path)
        }
        #expect(throws: PhoneManifestSigningError.slotKeyUnavailable) { try PhoneSlotKeyFile.loadOrCreate(self.keyFile) { Data([9]) } }
        try FileManager.default.setAttributes([.posixPermissions: 0o600], ofItemAtPath: keyFile.path)
        #expect(try Data(contentsOf: keyFile) == Data([1, 2, 3]))
    }

    /// Two callers that find no key file at once end up with one key.
    @Test func callersAtTheSameTimeMakeOneKey() async throws {
        _ = try folder.store()
        let file = keyFile
        let keys = await withTaskGroup(of: Data?.self) { group in
            for _ in 0..<8 {
                group.addTask { try? PhoneSlotKeyFile.loadOrCreate(file) { P256.KeyAgreement.PrivateKey().rawRepresentation } }
            }
            return await group.reduce(into: Set<Data?>()) { $0.insert($1) }
        }
        #expect(keys.count == 1)
        #expect(keys.first == (try Data(contentsOf: keyFile)))
    }

    /// A key agreement that fails for now is its own error, not a lost slot.
    @Test func aBusyKeyIsNotALostSlot() throws {
        let key = P256.KeyAgreement.PrivateKey()
        let sealed = try PhoneSlotSealer.software(key).seal(Data([1]), context: Data())
        let busy = PhoneSlotSealer(publicKey: key.publicKey) { _ in throw Busy() }
        #expect(throws: Busy()) { try busy.open(sealed, context: Data()) }
    }

    /// Temporary files a crash left are removed when the store opens; other files stay.
    @Test func leftoversOfACrashAreRemoved() throws {
        _ = try folder.store()
        let names = [".x.tmp", ".\(UUID().uuidString.lowercased()).slot~\(UUID().uuidString).tmp", ".slot.key~1.tmp"]
        for name in names {
            try Data([0]).write(to: folder.url.appendingPathComponent(name))
        }
        _ = try PhoneSlotKeyFile.loadOrCreate(keyFile) { Data([1]) }
        _ = try folder.store()
        let left = try FileManager.default.contentsOfDirectory(atPath: folder.url.path)
        #expect(left.allSatisfy { !$0.hasSuffix(".tmp") })
        #expect(left.contains("slot.key"))
    }

    /// Only the folder's flush failed: the new file is in place, and the error says so instead of "not written".
    @Test func aFailedFolderFlushIsNotAFailedWrite() throws {
        _ = try folder.store()
        let failing: (URL) throws -> Void = { _ in throw POSIXError(.EIO) }
        #expect(throws: PhoneManifestSigningError.writtenNotFlushed) {
            try SlotFiles.write(Data([7]), self.folder.url, "slot.key", exclusive: true, syncFolder: failing)
        }
        #expect(try Data(contentsOf: keyFile) == Data([7]))
    }

    /// A folder that cannot be used now, as before the first unlock: a typed error to retry, nothing removed.
    @Test func aFolderThatCannotBeUsedNowIsATypedError() throws {
        _ = try folder.store()
        let stray = folder.url.appendingPathComponent(".x~1.tmp")
        try Data([0]).write(to: stray)
        try FileManager.default.setAttributes([.posixPermissions: 0o500], ofItemAtPath: folder.url.path)
        defer {
            try? FileManager.default.setAttributes([.posixPermissions: 0o700], ofItemAtPath: folder.url.path)
        }
        #expect(throws: PhoneManifestSigningError.slotStoreUnavailable) { try self.folder.store() }
        #expect(FileManager.default.fileExists(atPath: stray.path))
    }
}
