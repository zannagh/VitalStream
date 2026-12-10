import Foundation
import Security

/// The pairing's items as generic passwords in the Keychain, one per slot under one service. They can be read after the
/// first unlock (background sync needs them) and stay on this device: no backup, no iCloud Keychain.
///
/// A value is never replaced in place. The new one is stored next to the old one first (under the slot's staging
/// account), so there is always one of them to read, whatever step fails (`KeychainCredentialStore+Swap`).
public struct KeychainCredentialStore: CredentialStore {
    private let service: String
    private let onWipe: @Sendable () -> Void
    let calls: any KeychainCalls

    public init(service: String = "me.zannagh.vitalstream.pairing", onWipe: @escaping @Sendable () -> Void = {}) {
        self.init(service: service, onWipe: onWipe, calls: SystemKeychain())
    }

    init(service: String, onWipe: @escaping @Sendable () -> Void, calls: any KeychainCalls) {
        self.service = service
        self.onWipe = onWipe
        self.calls = calls
    }

    public func didWipe() {
        onWipe()
    }

    /// The slot's value; a staged one when a swap stopped after the old value was deleted.
    public func read(_ slot: CredentialSlot) throws -> Data? {
        try value(at: slot.account) ?? value(at: slot.stagingAccount)
    }

    public func save(_ value: Data, in slot: CredentialSlot) throws {
        let status = calls.add(item(slot.account, value: value))
        switch status {
        case errSecSuccess:
            // Anything still staged is older than what was just stored.
            try remove(slot.stagingAccount)
        case errSecDuplicateItem:
            try swap(in: value, for: slot)
        default:
            throw CredentialStoreError(status: status)
        }
    }

    public func delete(_ slot: CredentialSlot) throws {
        try remove(slot.stagingAccount)
        try remove(slot.account)
    }

    /// The query that finds one account's item.
    func match(_ account: String) -> [String: Any] {
        [kSecClass as String: kSecClassGenericPassword, kSecAttrService as String: service, kSecAttrAccount as String: account]
    }

    /// A new item for `account`, with the device-only access class.
    func item(_ account: String, value: Data) -> [String: Any] {
        match(account).merging([
            kSecValueData as String: value,
            kSecAttrAccessible as String: kSecAttrAccessibleAfterFirstUnlockThisDeviceOnly,
        ]) { _, new in new }
    }

    /// Deletes `account`'s item; one that is not there is fine.
    func remove(_ account: String) throws {
        let status = calls.delete(match(account))
        if status != errSecSuccess && status != errSecItemNotFound {
            throw CredentialStoreError(status: status)
        }
    }

    private func value(at account: String) throws -> Data? {
        let query = match(account).merging([kSecReturnData as String: true, kSecMatchLimit as String: kSecMatchLimitOne]) { _, new in new }
        switch calls.copyData(query) {
        case (errSecItemNotFound, _):
            return nil
        case (errSecSuccess, let data?):
            return data
        case (let status, _):
            throw CredentialStoreError(status: status)
        }
    }
}

extension CredentialSlot {
    /// The Keychain account of the slot's value.
    var account: String { rawValue }
    /// Where a new value waits while it replaces the old one. The name is kept stable: a phone may hold one from an
    /// earlier version.
    var stagingAccount: String { rawValue + "#new" }
}
