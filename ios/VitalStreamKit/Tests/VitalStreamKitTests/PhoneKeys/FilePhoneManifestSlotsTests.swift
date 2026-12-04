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
        try store.createNewAccount(try proof(account.user))
        #expect(throws: PhoneManifestSigningError.slotExists) { try store.createNewAccount(try proof(account.user)) }
    }

    /// Another phone's key, a file moved to another account, or a changed byte: the slot cannot be opened.
    @Test func aSlotThisPhoneCannotOpenIsLost() throws {
        let store = try folder.store()
        try store.createNewAccount(try proof(account.user))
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
        #expect(throws: PhoneManifestSigningError.slotExists) { try store.createNewAccount(try proof(account.user)) }
    }

    /// A failed change leaves the file as it was, and reading alone does not write.
    @Test func onlyAWholeChangeIsWritten() throws {
        let store = try folder.store()
        try store.createNewAccount(try proof(account.user))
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
        try folder.store().createNewAccount(try proof(account.user))
        let first = try sign(account.genesis())
        try PhoneManifestSigner.confirm(first, userId: account.user, slots: try folder.store(), now: SignerHarness.today)
        let second = try sign(account.next(first))
        #expect(try sign(account.next(first)) == second)
        let resent = try PhoneManifestOutbox.after(counter: 0, userId: account.user, slots: try folder.store(), now: SignerHarness.today)
        #expect(resent == [first, second])
    }

    /// Twenty callers, each with its own file handle: one manifest is signed, and every caller gets its bytes.
    @Test func callersAtTheSameTimeSignOnce() async throws {
        try folder.store().createNewAccount(try proof(account.user))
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
        try store.createNewAccount(try proof(account.user))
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

    /// A phone that lost its folder cannot start the account again as new: only the server's word that it holds no
    /// manifest does, and only for that account.
    @Test func aNewAccountNeedsTheServersWord() throws {
        let store = try folder.store()
        try store.createNewAccount(try proof(account.user))
        try store.update(account.user) { $0.sent = [Data([1])] }
        folder.remove()
        let fresh = try folder.store()
        #expect(throws: PhoneManifestSigningError.newAccountUnproven) { try fresh.create(account.user, base: .newAccount) }
        #expect(NoServerManifest(userId: account.user, manifestStatus: 200) == nil)
        #expect(NoServerManifest(userId: account.user, manifestStatus: 404) == nil)
    }

    /// Bytes that decode but are not what the slot encodes to, here a second handover floor, are refused.
    @Test func aSlotThatIsNotCanonicalIsRefused() throws {
        let store = try folder.store()
        try store.createNewAccount(try proof(account.user))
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

    private func proof(_ user: UUID) throws -> NoServerManifest {
        try #require(NoServerManifest(userId: user, manifestStatus: 409))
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
