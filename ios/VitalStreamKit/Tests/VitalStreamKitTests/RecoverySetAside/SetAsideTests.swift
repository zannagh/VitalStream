import CryptoKit
import Foundation
import Testing
@testable import VitalStreamKit

/// Recoveries that are set aside: what is active always wins over a copy, copies of other accounts and devices are left
/// alone, and only the owner deletes one.
@MainActor
struct SetAsideTests {
    private let kit = SetAsideKit()
    private let user = FakeSyncServer.userId

    private var slotFile: URL { kit.folder.appendingPathComponent("\(user.uuidString.lowercased()).slot") }
    private var keysFile: URL { kit.folder.appendingPathComponent(PhoneRootKeyStore.fileName(user)) }

    private func archived() throws -> [Data] {
        try kit.state().files.filter { $0.key.hasSuffix(SlotFiles.archivedSuffix) }.map(\.value)
    }

    @Test func theListNamesTheServerAndTheTime_AndTheFileShowsNothing() async throws {
        defer { kit.phone.remove() }
        let record = try await kit.sentRecovery()
        let secret = try #require(try kit.credentials.read(.deviceSecret))
        let store = kit.launched()
        #expect(await kit.setAside(store))
        let entry = try #require(store.setAside.first)
        #expect(entry.server == record.server && entry.accountId == user && entry.setAsideAt == FakeSyncServer.now)
        let file = try #require(try kit.state().files.first { $0.key.hasSuffix(".parked") }?.value)
        #expect(file.range(of: secret) == nil && file.range(of: Data(secret.base64EncodedString().utf8)) == nil)
        #expect(file.range(of: Data("vitalstream.test".utf8)) == nil)
    }

    @Test func withoutTheOwnersYesNothingChanges() async throws {
        defer { kit.phone.remove() }
        let record = try await kit.sentRecovery()
        let before = try kit.state()
        let store = kit.launched()
        (store.owner as? StubAuthorizers)?.ownerAllows = false
        #expect(await !kit.setAside(store))
        #expect(store.state == .recovering(record))
        #expect(try kit.state() == before)
    }

    @Test func aRecoveryIsNotSetAsideDuringASend() async throws {
        defer { kit.phone.remove() }
        try await kit.sentRecovery()
        let store = kit.launched()
        let (answer, server) = AsyncStream.makeStream(of: Void.self)
        let send = Task { try await store.inRecovery { _ in for await _ in answer {} } }
        while !store.isRecoveryBusy {
            await Task.yield()
        }
        #expect(await !kit.setAside(store))
        #expect(store.notice == PairingTexts.recoveryBusy)
        server.finish()
        try await send.value
        #expect(await kit.setAside(store))
    }

    @Test func credentialsThatChangedMeanwhileAreNotDeleted() async throws {
        defer { kit.phone.remove() }
        let record = try await kit.sentRecovery()
        let store = kit.launched()
        let credentials = kit.credentials
        let rotated = DeviceSecret.random().bytes
        kit.onChange.withLock { $0 = { try credentials.save(rotated, in: .deviceSecret) } }
        #expect(await !kit.setAside(store))
        #expect(store.state == .recovering(record) && kit.launched().setAside.isEmpty)
        #expect(try credentials.read(.deviceSecret) == rotated)
    }

    @Test func continuingArchivesNewerActiveKeys() async throws {
        defer { kit.phone.remove() }
        try await kit.sentRecovery()
        let before = try kit.state()
        let store = kit.launched()
        #expect(await kit.setAside(store))
        let newer = Data("newer keys of the same account".utf8)
        try newer.write(to: keysFile)
        await kit.resume(try #require(store.setAside.first?.id), store)
        #expect(try kit.activeFiles(kit.state()) == kit.activeFiles(before))
        #expect(try archived() == [newer])
    }

    @Test func aRecoveryIsContinuedOnlyWhenNoPairingAndNoCodeIsOpen() async throws {
        defer { kit.phone.remove() }
        try await kit.sentRecovery()
        let store = kit.launched()
        #expect(await kit.setAside(store))
        let id = try #require(store.setAside.first?.id)
        try kit.credentials.save(Data("code".utf8), in: .enrollment)
        await kit.resume(id, store)
        #expect(store.state == .enterServer && store.notice == PairingTexts.enrolmentOpen)
        #expect(store.setAside.map(\.id) == [id])
    }

    @Test func theRepairLeavesAnotherOpenEnrolmentAlone() async throws {
        defer { kit.phone.remove() }
        try await kit.sentRecovery()
        let before = try kit.state()
        #expect(await kit.setAside(kit.launched()))
        // The crash came before the active files were removed, and a new code was scanned since.
        for (name, bytes) in kit.activeFiles(before) {
            try bytes.write(to: kit.folder.appendingPathComponent(name))
        }
        let open: [CredentialSlot: Data] = [.deviceKey: Data([1]), .deviceSecret: Data([2]), .enrollment: Data([3])]
        kit.credentials.replace(open)
        let store = kit.launched()
        #expect(store.state == .enterServer && store.setAside.count == 1)
        #expect(kit.credentials.values == open)
        #expect(try kit.activeFiles(kit.state()).isEmpty)
        #expect(try archived().isEmpty)
    }

    @Test func theSameAccountRecoveredWhileOneIsSetAsideKeepsBoth_AndOneIsDeletedAlone() async throws {
        defer { kit.phone.remove() }
        try await kit.sentRecovery()
        let first = kit.launched()
        #expect(await kit.setAside(first))
        let firstId = try #require(first.setAside.first?.id)

        // Another device of the same account: the repair leaves its files, though the copy holds others.
        let record = try kit.pairAnotherDevice(user)
        try Data("slot of the second".utf8).write(to: slotFile)
        let second = kit.launched()
        #expect(second.state == .recovering(record) && second.setAside.count == 1)
        #expect(try Data(contentsOf: slotFile) == Data("slot of the second".utf8))
        #expect(await kit.setAside(second))
        #expect(second.setAside.count == 2)

        let store = kit.launched()
        await store.deleteSetAside(firstId, slotFolder: kit.folder)
        #expect(store.setAside.count == 1 && kit.launched().setAside.map(\.id) == store.setAside.map(\.id))
        await kit.resume(try #require(store.setAside.first?.id), store)
        #expect(store.state == .recovering(record))
        #expect(try Data(contentsOf: slotFile) == Data("slot of the second".utf8))
    }

    @Test func continuingAnExpiredRecoveryKeepsItsKeys_AndItCanBeSetAsideAgain() async throws {
        defer { kit.phone.remove() }
        let record = try await kit.sentRecovery()
        let before = try kit.state()
        let store = kit.launched()
        #expect(await kit.setAside(store))
        await kit.resume(try #require(store.setAside.first?.id), store)
        let server = FakeRecoveryServer(answer: Data())
        server.down.withLock { $0 = DeviceSessionError.unpaired }
        let look = await store.lookAtRecovery(flow: PhoneRecoveryFlow(device: server)) { try kit.phone.folder.store() }
        #expect(look == .obstacle(.unknownDevice(accessMayHaveEnded: false)))
        #expect(store.state == .recovering(record))
        let after = try kit.state()
        #expect(after.credentials == before.credentials && kit.activeFiles(after) == kit.activeFiles(before))
        #expect(await kit.setAside(store))
        #expect(store.setAside.count == 1)
    }

    @Test func deletingNeedsTheOwner() async throws {
        defer { kit.phone.remove() }
        try await kit.sentRecovery()
        let store = kit.launched()
        #expect(await kit.setAside(store))
        (store.owner as? StubAuthorizers)?.ownerAllows = false
        await store.deleteSetAside(try #require(store.setAside.first?.id), slotFolder: kit.folder)
        #expect(store.setAside.count == 1 && kit.launched().setAside.count == 1)
    }

    @Test func aCopyThatDoesNotOpenIsShownAndNeverDeleted() async throws {
        defer { kit.phone.remove() }
        try FilePhoneManifestSlots.prepare(kit.folder)
        let id = UUID()
        let file = kit.folder.appendingPathComponent("\(id.uuidString.lowercased()).parked")
        try Data("damaged".utf8).write(to: file)
        let store = kit.launched()
        #expect(store.setAside.map(\.id) == [id] && store.setAside.first?.server == nil)
        await kit.resume(id, store)
        #expect(store.state == .enterServer && store.notice == PairingTexts.notContinued)
        #expect(try Data(contentsOf: file) == Data("damaged".utf8))
    }

    @Test func withoutTheSlotKeyTheRawFilesAreArchivedAndTheRecoveryIsLeft() async throws {
        defer { kit.phone.remove() }
        try await kit.sentRecovery()
        let before = try kit.state()
        let store = kit.launched()
        #expect(await store.setRecoveryAside(folder: kit.folder) { throw PhoneManifestSigningError.slotKeyLost })
        #expect(store.state == .enterServer && store.notice == PairingTexts.setAsideKeyLost)
        #expect(kit.credentials.slots.isEmpty)
        #expect(try Set(archived()) == Set(kit.activeFiles(before).values))
    }

    @Test func handingTheAccountOverDeletesItsSetAsideKeys_AndNoOthers() async throws {
        defer { kit.phone.remove() }
        try await kit.sentRecovery()
        let slots = try kit.phone.folder.store()
        let store = kit.launched()
        #expect(await kit.setAside(store))
        let other = try kit.pairAnotherDevice(UUID())
        #expect(await kit.setAside(kit.launched()))
        try Data("wrapped".utf8).write(to: kit.folder.appendingPathComponent(PhoneRootKeyStore.keyFileName))

        // Unpaired without a handoff: everything stays.
        try PhoneKeyRetirement.retire(user, slots: slots)
        #expect(kit.launched().setAside.count == 2)
        // A handoff of older keys, abandoned and forgotten, costs nothing.
        try PhoneKeyRetirement.markHandedOver(user, keyEpoch: 2, folder: kit.folder)
        try PhoneKeyRetirement.retire(user, slots: slots)
        #expect(kit.launched().setAside.count == 2)
        try PhoneKeyRetirement.markHandedOver(user, keyEpoch: 3, folder: kit.folder)
        try PhoneKeyRetirement.retire(user, slots: slots)
        #expect(kit.launched().setAside.map(\.accountId) == [other.accountId])
        // The other account's copy still needs the shared key.
        #expect(try kit.state().files[PhoneRootKeyStore.keyFileName] != nil)
    }
}
