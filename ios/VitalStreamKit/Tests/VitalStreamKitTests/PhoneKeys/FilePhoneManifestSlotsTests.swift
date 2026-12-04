import CryptoKit
import Foundation

import Testing
@testable import VitalStreamKit

/// The slot files: a lost or foreign slot never looks like a new account, writes are whole, and callers wait their turn.
final class FilePhoneManifestSlotsTests {
    private let folder = SlotFolder()
    private let account = SignerHarness()

    deinit {
        folder.remove()
    }

    @Test func aMissingSlotIsNotANewAccount() throws {
        let store = try folder.store()
        #expect(throws: PhoneManifestSigningError.noSlot) { try store.update(account.user) { $0 } }
        try SlotFolder.startNewAccount(store, account.user)
        #expect(throws: PhoneManifestSigningError.slotExists) { try SlotFolder.startNewAccount(store, account.user) }
    }

    /// Another phone's key, a file moved to another account, or a changed byte: the slot cannot be opened.
    @Test func aSlotThisPhoneCannotOpenIsLost() throws {
        let store = try folder.store()
        try SlotFolder.startNewAccount(store, account.user)
        #expect(throws: PhoneManifestSigningError.slotUnreadable) {
            try folder.store(key: P256.KeyAgreement.PrivateKey()).update(account.user) { $0 }
        }
        let other = UUID()
        try FileManager.default.copyItem(at: store.file(account.user), to: store.file(other))
        #expect(throws: PhoneManifestSigningError.slotUnreadable) { try store.update(other) { $0 } }
        var bytes = try Data(contentsOf: store.file(account.user))
        bytes[bytes.count - 1] ^= 1
        try bytes.write(to: store.file(account.user))
        #expect(throws: PhoneManifestSigningError.slotUnreadable) { try store.update(account.user) { $0 } }
        #expect(throws: PhoneManifestSigningError.slotExists) { try SlotFolder.startNewAccount(store, account.user) }
    }

    /// A failed change leaves the file as it was, and reading alone does not write.
    @Test func onlyAWholeChangeIsWritten() throws {
        let store = try folder.store()
        try SlotFolder.startNewAccount(store, account.user)
        let before = try Data(contentsOf: store.file(account.user))
        #expect(throws: VectorError.missing) {
            try store.update(account.user) { slot in
                slot.sent = [Data([1])]
                throw VectorError.missing
            }
        }
        _ = try store.update(account.user) { $0.unconfirmed }
        #expect(try Data(contentsOf: store.file(account.user)) == before)
        let names = try FileManager.default.contentsOfDirectory(atPath: folder.url.path)
        #expect(names.allSatisfy { !$0.hasSuffix(".tmp") })
    }

    @Test func theFolderIsLeftOutOfBackups() throws {
        let store = try folder.store()
        #expect(try store.folder.resourceValues(forKeys: [.isExcludedFromBackupKey]).isExcludedFromBackup == true)
    }

    /// The signer on files: sign, confirm, sign again, and send again, through new store values each time.
    @Test func theSignerWorksOnFiles() throws {
        try SlotFolder.startNewAccount(try folder.store(), account.user)
        let first = try sign(account.genesis())
        try PhoneManifestSigner.confirm(first, userId: account.user, slots: try folder.store(), now: SignerHarness.today)
        let second = try sign(account.next(first))
        #expect(try sign(account.next(first)) == second)
        let resent = try PhoneManifestOutbox.after(counter: 0, userId: account.user, slots: try folder.store(), now: SignerHarness.today)
        #expect(resent == [first, second])
    }

    /// Twenty callers, each with its own file handle: one manifest is signed, and every caller gets its bytes.
    @Test func callersAtTheSameTimeSignOnce() async throws {
        try SlotFolder.startNewAccount(try folder.store(), account.user)
        let wanted = account.genesis()
        let folder = folder
        let identity = account.identity
        let results = await withTaskGroup(of: Data?.self) { group in
            for _ in 0..<20 {
                group.addTask { try? Self.sign(wanted, identity, folder) }
            }
            return await group.reduce(into: Set<Data?>()) { $0.insert($1) }
        }
        #expect(results.count == 1)
        #expect(try folder.store().update(account.user) { $0.unconfirmed.count } == 1)
    }

    #if os(macOS)
    /// Another process holds the lock: the update waits until it lets go.
    @Test func anotherProcessHoldingTheLockIsWaitedFor() throws {
        let store = try folder.store()
        try SlotFolder.startNewAccount(store, account.user)
        let lock = folder.url.appendingPathComponent("\(account.user.uuidString.lowercased()).slot.lock").path
        let holder = Process()
        holder.executableURL = URL(fileURLWithPath: "/usr/bin/python3")
        holder.arguments = ["-I", "-c", "import fcntl,sys,time\nf=open(sys.argv[1],'a')\nfcntl.flock(f,fcntl.LOCK_EX)\nprint('held',flush=True)\ntime.sleep(1.5)", lock]
        let output = Pipe()
        holder.standardOutput = output
        try holder.run()
        defer {
            holder.waitUntilExit()
        }
        _ = output.fileHandleForReading.availableData
        let start = Date()
        _ = try store.update(account.user) { $0.unconfirmed }
        #expect(Date().timeIntervalSince(start) > 1.0)
    }
    #endif

    /// A phone that lost its folder cannot start the account again as new. No HTTP status makes the proof: outside a
    /// debug build `NoServerManifest`'s only initializer is private. Here: the other ways to start are refused.
    @Test func noHTTPStatusStartsANewAccount() throws {
        let store = try folder.store()
        try SlotFolder.startNewAccount(store, account.user)
        try store.update(account.user) { $0.sent = [Data([1])] }
        folder.remove()
        let fresh = try folder.store()
        #expect(throws: PhoneManifestSigningError.newAccountUnproven) { try fresh.create(account.user, base: .newAccount) }
        #expect(throws: PhoneManifestSigningError.noSlot) { try fresh.update(account.user) { $0 } }
    }

    /// No change turns an account's slot into a new account's, which would let it sign a second genesis.
    @Test func noUpdateMakesANewAccount() throws {
        let store = try folder.store()
        let old = ManifestPin(userId: account.user, identityKey: Data(count: 32), keyEpoch: 1, counter: 1, manifestHash: Data(count: 32))
        try store.create(account.user, base: .serverKeys(signed: Data([0]), pin: old))
        #expect(throws: PhoneManifestSigningError.newAccountUnproven) { try store.update(account.user) { $0.base = .newAccount } }
        #expect(try store.update(account.user) { $0.base } == .serverKeys(signed: Data([0]), pin: old))
    }

    /// Reading back what an earlier write left unflushed flushes the folder first, so the bytes returned are on the drive.
    @Test func aReadFlushesWhatAnEarlierWriteDidNot() throws {
        try SlotFolder.startNewAccount(try folder.store(), account.user)
        let failing = try folder.store { _ in throw POSIXError(.EIO) }
        #expect(throws: PhoneManifestSigningError.writtenNotFlushed) { try failing.update(account.user) { $0.unconfirmed } }
        #expect(try folder.store().update(account.user) { $0.unconfirmed } == [])
    }

    /// Bytes that decode but are not what the slot encodes to, here a second handover floor, are refused.
    @Test func aSlotThatIsNotCanonicalIsRefused() throws {
        let store = try folder.store()
        try SlotFolder.startNewAccount(store, account.user)
        let slot = PhoneManifestSlot(base: .confirmed(PhoneSlotStoreContractTests.pin(floorMs: nil, usedKeys: 0)))
        let plain = try PhoneManifestSlotCodec.encode(slot)
        let doubled = plain.dropLast(60) + (try CanonWriter.encode { writer in
            for value: Int64 in [2, 5, 6, 0, 0, 0, 0, 0] {
                try writer.add(value)
            }
        })
        #expect(try PhoneManifestSlotCodec.decode(plain) == slot)
        let sealed = try PhoneSlotSealer.software(folder.key).seal(doubled, context: try context(account.user))
        try sealed.write(to: store.file(account.user))
        #expect(throws: VS1Error.malformedEncoding) { try store.update(account.user) { $0 } }
    }

    private func context(_ user: UUID) throws -> Data {
        try CanonWriter.encode { writer in
            try writer.addASCII("VS1")
            try writer.addASCII("phone-slot")
            try writer.add(user)
        }
    }

    private func sign(_ manifest: PhoneManifest) throws -> Data {
        try Self.sign(manifest, account.identity, folder)
    }

    private static func sign(_ manifest: PhoneManifest, _ identity: Curve25519.Signing.PrivateKey, _ folder: SlotFolder) throws -> Data {
        let store = try folder.store()
        return try TimeAnswering.answering(SignerHarness.today, server: SignerHarness.today, delay: 0) { clock in
            try PhoneManifestSigner.sign(manifest, identityKey: identity, slots: store, clock: clock)
        }
    }
}
