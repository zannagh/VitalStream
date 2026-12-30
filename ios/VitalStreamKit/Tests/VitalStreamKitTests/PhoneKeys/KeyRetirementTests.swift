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
}
