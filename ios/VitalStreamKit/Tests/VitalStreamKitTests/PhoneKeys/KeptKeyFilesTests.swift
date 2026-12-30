import CryptoKit
import Foundation
import Testing
@testable import VitalStreamKit

/// Key files share one Secure Enclave key: it goes only with the last file that needs it, and keys are archived before
/// others take their place.
struct KeptKeyFilesTests {
    private let folder = SlotFolder()
    private let store: PhoneRootKeyStore
    private let opener: PhoneSlotSealer

    init() throws {
        try FilePhoneManifestSlots.prepare(folder.url)
        opener = .software(folder.key)
        store = PhoneRootKeyStore(folder: folder.url, sealer: opener)
        try Data("wrapped".utf8).write(to: folder.url.appendingPathComponent(PhoneRootKeyStore.keyFileName))
    }

    private var hasSharedKey: Bool {
        FileManager.default.fileExists(atPath: folder.url.appendingPathComponent(PhoneRootKeyStore.keyFileName).path)
    }

    private func archivedKeys(_ user: UUID) throws -> [String] {
        try SlotFiles.names(folder.url).filter {
            $0.hasPrefix("\(PhoneRootKeyStore.fileName(user)).") && $0.hasSuffix(SlotFiles.archivedSuffix)
        }
    }

    @Test func handingOverOneAccountKeepsAnotherReadable() throws {
        defer { folder.remove() }
        let (a, b) = (UUID(), UUID())
        let plan = try PhoneMovePlan.genesis(userId: a, phoneId: UUID())
        try store.store(plan)
        try store.store(try PhoneMovePlan.genesis(userId: b, phoneId: UUID()))

        try PhoneRootKeyStore.forget(userId: b, upTo: 1, in: folder.url)
        #expect(!PhoneRootKeyStore.holdsKeys(folder: folder.url, userId: b))
        #expect(hasSharedKey)
        let kept = try store.rootKey(userId: a, opener: opener)
        #expect(kept.withUnsafeBytes { Data($0) } == plan.keys.rootKey.withUnsafeBytes { Data($0) })

        try PhoneRootKeyStore.forget(userId: a, upTo: 1, in: folder.url)
        #expect(!hasSharedKey)
    }

    @Test(arguments: [".pending-keys", ".keys.1-a.archived", ".parked"])
    func everyKindOfKeptKeysNeedsTheSharedKey(_ kind: String) throws {
        defer { folder.remove() }
        let user = UUID()
        try store.store(try PhoneMovePlan.genesis(userId: user, phoneId: UUID()))
        let other = folder.url.appendingPathComponent(UUID().uuidString.lowercased() + kind)
        try Data([1]).write(to: other)
        try PhoneRootKeyStore.forget(userId: user, upTo: 1, in: folder.url)
        #expect(hasSharedKey)
    }

    @Test func handingOverDeletesTheAccountsArchivedKeysToo() throws {
        defer { folder.remove() }
        let user = UUID()
        try store.store(try PhoneMovePlan.genesis(userId: user, phoneId: UUID()))
        try store.store(try PhoneMovePlan.genesis(userId: user, phoneId: UUID()))
        #expect(try archivedKeys(user).count == 1)
        try PhoneRootKeyStore.forget(userId: user, upTo: 1, in: folder.url)
        #expect(try archivedKeys(user).isEmpty)
        #expect(!hasSharedKey)
    }

    @Test func nothingIsStoredUnderASharedKeyThatWasDeletedMeanwhile() throws {
        defer { folder.remove() }
        let (a, b) = (UUID(), UUID())
        let opened = PhoneRootKeyStore(folder: folder.url, sealer: opener, wrappedKey: Data("wrapped".utf8))
        try opened.store(try PhoneMovePlan.genesis(userId: a, phoneId: UUID()))
        try PhoneRootKeyStore.forget(userId: a, upTo: 1, in: folder.url)
        #expect(throws: PhoneManifestSigningError.slotKeyUnavailable) {
            try opened.store(try PhoneMovePlan.genesis(userId: b, phoneId: UUID()))
        }
        #expect(!PhoneRootKeyStore.holdsKeys(folder: folder.url, userId: b))
    }

    @Test func anArchivedSlotDoesNotNeedIt() throws {
        defer { folder.remove() }
        let user = UUID()
        try store.store(try PhoneMovePlan.genesis(userId: user, phoneId: UUID()))
        try Data([1]).write(to: folder.url.appendingPathComponent("\(user.uuidString.lowercased()).slot.1-a.archived"))
        try PhoneRootKeyStore.forget(userId: user, upTo: 1, in: folder.url)
        #expect(!hasSharedKey)
    }

    @Test func otherKeysAreArchivedBeforeTheyAreReplaced_TheSameKeysAreNot() throws {
        defer { folder.remove() }
        let user = UUID()
        let file = folder.url.appendingPathComponent(PhoneRootKeyStore.fileName(user))
        let first = try PhoneMovePlan.genesis(userId: user, phoneId: UUID())
        try store.store(first)
        try store.store(first)
        #expect(try archivedKeys(user).isEmpty)

        let bytes = try Data(contentsOf: file)
        try store.store(try PhoneMovePlan.genesis(userId: user, phoneId: UUID()))
        let archived = try #require(try archivedKeys(user).first)
        #expect(try Data(contentsOf: folder.url.appendingPathComponent(archived)) == bytes)
        #expect(try Data(contentsOf: file) != bytes)
    }
}
