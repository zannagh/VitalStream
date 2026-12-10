import Foundation
import Security
import Testing
@testable import VitalStreamKit

/// The Keychain store's steps against a fake Keychain: a value is stored next to the old one before the old one goes,
/// so a failure at any step leaves one value to read. Never the system Keychain.
struct KeychainCredentialStoreTests {
    let keychain = FakeKeychain()
    var store: KeychainCredentialStore { KeychainCredentialStore(service: "synthetic", onWipe: {}, calls: keychain) }
    let old = Data("old".utf8)
    let new = Data("new".utf8)

    @Test func aFirstValueIsStoredForThisDeviceOnly_AndRead() throws {
        try store.save(old, in: .deviceSecret)
        #expect(try store.read(.deviceSecret) == old)
        #expect(keychain.accessClass(of: "device-secret") == kSecAttrAccessibleAfterFirstUnlockThisDeviceOnly as String)
        #expect(try store.read(.pendingSecret) == nil)
    }

    @Test func aSecondValueReplacesTheFirst_AndNothingStaysStaged() throws {
        try store.save(old, in: .deviceSecret)
        try store.save(new, in: .deviceSecret)
        #expect(try store.read(.deviceSecret) == new)
        #expect(keychain.accounts.keys.sorted() == ["device-secret"])
    }

    @Test func whenStagingFails_TheOldValueStays() throws {
        try store.save(old, in: .deviceSecret)
        keychain.fail(.add("device-secret#new"))
        #expect(throws: CredentialStoreError(status: errSecIO)) { try store.save(new, in: .deviceSecret) }
        #expect(try store.read(.deviceSecret) == old)
    }

    @Test func whenTheOldValueCannotGo_ItStays_AndTheStagedOneIsRemoved() throws {
        try store.save(old, in: .deviceSecret)
        keychain.fail(.delete("device-secret"))
        #expect(throws: CredentialStoreError(status: errSecIO)) { try store.save(new, in: .deviceSecret) }
        #expect(keychain.accounts == ["device-secret": old])
    }

    @Test func whenTheRenameFails_TheValueIsStoredUnderItsOwnAccount() throws {
        try store.save(old, in: .deviceSecret)
        keychain.fail(.update("device-secret#new"))
        try store.save(new, in: .deviceSecret)
        #expect(keychain.accounts == ["device-secret": new])
    }

    @Test func whenEverythingAfterTheDeleteFails_TheStagedValueIsRead_AndTheNextSaveCleansUp() throws {
        try store.save(old, in: .deviceSecret)
        keychain.fail(.update("device-secret#new"))
        keychain.fail(.add("device-secret"))
        #expect(throws: CredentialStoreError(status: errSecIO)) { try store.save(new, in: .deviceSecret) }
        #expect(try store.read(.deviceSecret) == new)
        keychain.heal()
        try store.save(new, in: .deviceSecret)
        #expect(keychain.accounts == ["device-secret": new])
    }

    @Test func deleteRemovesBothAccounts_AndAMissingItemIsFine() throws {
        try store.save(old, in: .pairing)
        #expect(keychain.add([kSecAttrAccount as String: "pairing#new", kSecValueData as String: new]) == errSecSuccess)
        try store.delete(.pairing)
        try store.delete(.pairing)
        #expect(keychain.accounts.isEmpty)
    }

    @Test func aStoreThatCannotBeReadThrows_NeverAnswersNil() {
        keychain.fail(.copy("pairing"), with: errSecInteractionNotAllowed)
        #expect(throws: CredentialStoreError(status: errSecInteractionNotAllowed)) { try store.read(.pairing) }
    }

    @Test func wipeTakesThePairingFirst_TellsTheStore_AndKeepsTheInstallMarker() throws {
        let order = Locked<[String]>([])
        let recording = KeychainCredentialStore(service: "synthetic", onWipe: { order.withLock { $0.append("wiped") } }, calls: keychain)
        for slot in CredentialSlot.allCases {
            try recording.save(Data([1]), in: slot)
        }
        keychain.fail(.delete("manifest-pin"))
        #expect(throws: CredentialStoreError(status: errSecIO)) { try recording.wipe() }
        #expect(keychain.accounts["pairing"] == nil)
        #expect(order.withLock { $0 } == ["wiped"])
        keychain.heal()
        try recording.wipe()
        #expect(keychain.accounts.keys.sorted() == ["install-marker"])
    }
}
