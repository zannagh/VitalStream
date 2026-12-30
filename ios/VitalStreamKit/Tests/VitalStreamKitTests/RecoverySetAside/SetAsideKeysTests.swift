import Foundation
import Testing
@testable import VitalStreamKit

/// Other keys of an account whose recovery is continued: the owner is asked, and they are kept as an entry of their own.
@MainActor
struct SetAsideKeysTests {
    private let kit = SetAsideKit()
    private let user = FakeSyncServer.userId
    private let newer = Data("newer keys of the same account".utf8)

    private var keysFile: URL { kit.folder.appendingPathComponent(PhoneRootKeyStore.fileName(user)) }

    /// The recovery is set aside, then the same account got other keys on this iPhone.
    private func setAsideWithNewerKeys() async throws -> (store: PairingStore, id: UUID, record: PairingRecord, before: KeptState) {
        let record = try await kit.sentRecovery()
        let before = try kit.state()
        let store = kit.launched()
        #expect(await kit.setAside(store))
        try newer.write(to: keysFile)
        return (store, try #require(store.setAside.first?.id), record, before)
    }

    @Test func continuingAsksFirstAndChangesNothing() async throws {
        defer { kit.phone.remove() }
        let (store, id, _, _) = try await setAsideWithNewerKeys()
        let before = try kit.state()
        #expect(await kit.resume(id, store))
        #expect(store.state == .enterServer && store.notice == nil && store.setAside.map(\.id) == [id])
        #expect(try kit.state() == before)
    }

    @Test func afterTheYesTheOtherKeysAreAnEntryThatCanOnlyBeDeleted() async throws {
        defer { kit.phone.remove() }
        let (store, id, record, before) = try await setAsideWithNewerKeys()
        #expect(await !kit.resume(id, store, keepingOtherKeys: true))
        #expect(store.state == .recovering(record))
        let after = try kit.state()
        #expect(kit.activeFiles(after) == kit.activeFiles(before) && after.credentials == before.credentials)
        #expect(!after.files.keys.contains { $0.hasSuffix(SlotFiles.archivedSuffix) })
        let entry = try #require(store.setAside.first)
        #expect(store.setAside.count == 1 && entry.isKeysOnly && entry.server == record.server && entry.accountId == user)
        #expect(try kit.parking(store).parked.open(entry.id).keys == newer)

        // Set aside again, both are listed; the keys alone are not continued.
        #expect(await kit.setAside(store))
        #expect(store.setAside.count == 2)
        #expect(await !kit.resume(entry.id, store))
        #expect(store.state == .enterServer && store.setAside.count == 2)
        await kit.delete(entry.id, store)
        #expect(store.setAside.map(\.isKeysOnly) == [false] && kit.launched().setAside.count == 1)
    }

    @Test func aLaunchLeavesOtherKeysWhereTheyAre_SoContinuingStillAsks() async throws {
        defer { kit.phone.remove() }
        let (_, id, _, _) = try await setAsideWithNewerKeys()
        let store = kit.launched()
        #expect(try Data(contentsOf: keysFile) == newer)
        #expect(await kit.resume(id, store))
    }

    @Test func aFullDiskOnTheWayLosesNeither_AndMakesNoSecondEntry() async throws {
        defer { kit.phone.remove() }
        let (_, id, record, _) = try await setAsideWithNewerKeys()
        let aside = try kit.state()
        var index = 0
        var wasFull = true
        while wasFull {
            try kit.restore(aside)
            let store = kit.launched()
            wasFull = await kit.fail(from: index) { await kit.resume(id, store, keepingOtherKeys: true) }
            if store.state == .enterServer {
                await kit.resume(id, store, keepingOtherKeys: true)
            }
            #expect(store.state == .recovering(record), "full disk from change \(index)")
            #expect(kit.launched().setAside.map(\.isKeysOnly) == [true], "full disk from change \(index)")
            index += 1
        }
        #expect(index >= 4)
    }

    @Test func deletingAnEntryDeletesTheOlderCopiesOfItsDeviceFirst() async throws {
        defer { kit.phone.remove() }
        try await kit.sentRecovery()
        let store = kit.launched()
        #expect(await kit.setAside(store))
        let old = try #require(try kit.state().files.first { $0.key.hasSuffix(".parked") })
        await kit.resume(try #require(store.setAside.first?.id), store)
        // The older copy is back each time, as if deleting it had failed.
        try old.value.write(to: kit.folder.appendingPathComponent(old.key))
        #expect(await kit.setAside(store))
        let id = try #require(store.setAside.first?.id)
        try old.value.write(to: kit.folder.appendingPathComponent(old.key))
        let both = try kit.state()

        let states = try await kit.states { await kit.delete(id, store) }
        #expect(states.map { $0.files.keys.contains(old.key) } == [true, false, false])
        #expect(states.map { $0.files.keys.filter { $0.hasSuffix(".parked") }.count } == [2, 1, 0])
        #expect(store.setAside.isEmpty && kit.launched().setAside.isEmpty)

        // Only the older one is deleted when it was the one asked for.
        try kit.restore(both)
        let oldId = try #require(UUID(uuidString: String(old.key.dropLast(".parked".count))))
        await kit.delete(oldId, store)
        #expect(store.setAside.map(\.id) == [id] && store.notice == nil)

        // The older one cannot be deleted: the entry stays the newest one.
        try kit.restore(both)
        _ = await kit.fail(from: 0) { await kit.delete(id, store) }
        #expect(store.setAside.map(\.id) == [id] && store.notice == PairingTexts.setAsideNotDeleted)
    }
}
