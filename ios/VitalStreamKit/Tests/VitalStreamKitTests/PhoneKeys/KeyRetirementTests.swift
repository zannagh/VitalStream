import CryptoKit
import Foundation
import Testing
@testable import VitalStreamKit

/// Deleting keys after a handover: only what was handed over, and until it is really gone.
@MainActor
struct KeyRetirementTests {
    private let kit = SetAsideKit()
    private let user = FakeSyncServer.userId

    private func holdsKeys() -> Bool {
        PhoneRootKeyStore.holdsKeys(folder: kit.folder, userId: user)
    }

    private func storeKeys() throws -> PhoneRootKeyStore {
        try FilePhoneManifestSlots.prepare(kit.folder)
        let store = PhoneRootKeyStore(folder: kit.folder, sealer: .software(kit.phone.folder.key))
        try store.store(try PhoneMovePlan.genesis(userId: user, phoneId: UUID()))
        return store
    }

    @Test func keysOfALaterEpochSurviveAnAbandonedHandoff() throws {
        defer { kit.phone.remove() }
        _ = try storeKeys()
        let slots = try kit.phone.folder.store()
        try PhoneKeyRetirement.markHandedOver(user, keyEpoch: 0, folder: kit.folder)
        try PhoneKeyRetirement.retire(user, slots: slots)
        #expect(holdsKeys())
        try PhoneKeyRetirement.markHandedOver(user, keyEpoch: 1, folder: kit.folder)
        try PhoneKeyRetirement.retire(user, slots: slots)
        #expect(!holdsKeys())
    }

    @Test func aMarkerWithoutAnEpochDeletesNothing_AndGoes() throws {
        defer { kit.phone.remove() }
        _ = try storeKeys()
        let marker = kit.folder.appendingPathComponent("\(user.uuidString.lowercased()).handed-over")
        try Data().write(to: marker)
        #expect(try PhoneKeyRetirement.due(in: kit.folder).isEmpty)
        try PhoneKeyRetirement.retire(user, slots: try kit.phone.folder.store())
        #expect(holdsKeys())
        #expect(!FileManager.default.fileExists(atPath: marker.path))
    }

    @Test func aNewAccountsFirstKeysAreNotTakenForTheHandedOverOnes() throws {
        defer { kit.phone.remove() }
        let store = try storeKeys()
        try PhoneKeyRetirement.markHandedOver(user, keyEpoch: 5, folder: kit.folder)
        // The account was reset and set up on this iPhone again.
        try store.store(try PhoneMovePlan.genesis(userId: user, phoneId: UUID()))
        try PhoneKeyRetirement.retire(user, slots: try kit.phone.folder.store())
        #expect(holdsKeys())
    }

    @Test func aDeletionThatFailsIsReported_AndFinishedAtTheNextLaunch() async throws {
        defer { kit.phone.remove() }
        try await kit.sentRecovery()
        #expect(await kit.setAside(kit.launched()))
        let sharedKey = kit.folder.appendingPathComponent(PhoneRootKeyStore.keyFileName)
        try Data("wrapped".utf8).write(to: sharedKey)
        try PhoneKeyRetirement.markHandedOver(user, keyEpoch: 3, folder: kit.folder)
        #expect(throws: POSIXError.self) {
            try PhoneKeyRetirement.retire(user, slots: try kit.phone.folder.store()) { throw POSIXError(.EIO) }
        }
        #expect(try PhoneKeyRetirement.due(in: kit.folder).map(\.userId) == [user])
        #expect(FileManager.default.fileExists(atPath: sharedKey.path))

        #expect(kit.launched().setAside.isEmpty)
        #expect(try PhoneKeyRetirement.due(in: kit.folder).isEmpty)
        #expect(!FileManager.default.fileExists(atPath: sharedKey.path))
    }

    @Test func keysAreDeletedAlsoWhenTheMarkerCannotBeMadeDue() throws {
        defer { kit.phone.remove() }
        _ = try storeKeys()
        try PhoneKeyRetirement.markHandedOver(user, keyEpoch: 1, folder: kit.folder)
        try PhoneKeyRetirement.retire(user, slots: try kit.phone.folder.store(), markDue: { _, _ in throw POSIXError(.ENOSPC) })
        #expect(!holdsKeys())
        #expect(try !kit.state().files.keys.contains { $0.contains(".handed-over") })
    }

    @Test func aMarkerThatCouldNotBeMadeDueIsTriedAgain_SoTheNextLaunchGoesOn() async throws {
        defer { kit.phone.remove() }
        try await kit.sentRecovery()
        #expect(await kit.setAside(kit.launched()))
        try PhoneKeyRetirement.markHandedOver(user, keyEpoch: 3, folder: kit.folder)
        var tries = 0
        #expect(throws: POSIXError.self) {
            try PhoneKeyRetirement.retire(
                user, slots: try kit.phone.folder.store(), willChange: { throw POSIXError(.EIO) },
                markDue: { user, folder in
                    tries += 1
                    guard tries > 1 else { throw POSIXError(.ENOSPC) }
                    try PhoneKeyRetirement.markDue(user, folder)
                })
        }
        #expect(try PhoneKeyRetirement.due(in: kit.folder).map(\.userId) == [user])
        #expect(kit.launched().setAside.isEmpty)
        #expect(try PhoneKeyRetirement.due(in: kit.folder).isEmpty)
    }

    @Test func aDamagedKeyFileKeepsNoOtherFromBeingDeleted() async throws {
        defer { kit.phone.remove() }
        // The active file is read first, so everything else comes after the damaged one.
        let store = try storeKeys()
        try store.store(try PhoneMovePlan.genesis(userId: user, phoneId: UUID()))
        let active = kit.folder.appendingPathComponent(PhoneRootKeyStore.fileName(user))
        try Data("damaged".utf8).write(to: active)
        let parked = try kit.phone.folder.store().parked()
        let damaged = try parked.add(keysAlone(Data("damaged".utf8)))
        let file = PhoneKeyFile(keyEpoch: 1, sealedRootKey: Data(), seals: [], ownKeys: Data())
        for _ in 0..<4 {
            _ = try parked.add(keysAlone(try JSONEncoder().encode(file)))
        }
        try PhoneKeyRetirement.markHandedOver(user, keyEpoch: 1, folder: kit.folder)
        try PhoneKeyRetirement.retire(user, slots: try kit.phone.folder.store())
        #expect(try Data(contentsOf: active) == Data("damaged".utf8))
        #expect(try SlotFiles.archivedNames(kit.folder, PhoneRootKeyStore.fileName(user)).isEmpty)
        #expect(try ParkedRecoveries.ids(kit.folder) == [damaged])
    }

    private func keysAlone(_ keys: Data) -> ParkedRecovery {
        ParkedRecovery(parkedAtMs: 0, generation: 0, accountId: user, credentials: nil, slot: nil, keys: keys)
    }
}
