import Foundation
import Security

/// Keeps the pairing in the Keychain as generic passwords, one item per slot. Items are readable after the first
/// unlock (for background sync) and never leave this device (no backup, no iCloud Keychain).
public struct KeychainCredentialStore: CredentialStore {
    private let service: String
    private let onWipe: @Sendable () -> Void

    public init(
        service: String = "me.zannagh.vitalstream.pairing",
        onWipe: @escaping @Sendable () -> Void = {}
    ) {
        self.service = service
        self.onWipe = onWipe
    }

    public func didWipe() {
        onWipe()
    }

    /// Falls back to the scratch item, which holds the value if a replacement stopped between its two last steps.
    public func read(_ slot: CredentialSlot) throws -> Data? {
        try read(account: slot.rawValue) ?? read(account: scratchAccount(slot))
    }

    public func save(_ value: Data, in slot: CredentialSlot) throws {
        let item = newItem(account: slot.rawValue, value: value)
        // Add first: an item is replaced only once the new one is stored, so a failed write never loses the value.
        let status = SecItemAdd(item as CFDictionary, nil)
        switch status {
        case errSecSuccess:
            // A leftover scratch item is older than this value now.
            try delete(account: scratchAccount(slot))
        case errSecDuplicateItem:
            try replace(item, in: slot)
        default:
            throw CredentialStoreError(status: status)
        }
    }

    public func delete(_ slot: CredentialSlot) throws {
        try delete(account: scratchAccount(slot))
        try delete(account: slot.rawValue)
    }

    func delete(account: String) throws {
        let status = SecItemDelete(query(account: account) as CFDictionary)
        guard status == errSecSuccess || status == errSecItemNotFound else {
            throw CredentialStoreError(status: status)
        }
    }

    func newItem(account: String, value: Data) -> [String: Any] {
        var item = query(account: account)
        item[kSecValueData as String] = value
        item[kSecAttrAccessible as String] = kSecAttrAccessibleAfterFirstUnlockThisDeviceOnly
        return item
    }

    func query(account: String) -> [String: Any] {
        [
            kSecClass as String: kSecClassGenericPassword,
            kSecAttrService as String: service,
            kSecAttrAccount as String: account,
        ]
    }

    func scratchAccount(_ slot: CredentialSlot) -> String {
        slot.rawValue + "#new"
    }

    private func read(account: String) throws -> Data? {
        var request = query(account: account)
        request[kSecReturnData as String] = true
        request[kSecMatchLimit as String] = kSecMatchLimitOne
        var result: CFTypeRef?
        let status = SecItemCopyMatching(request as CFDictionary, &result)
        if status == errSecItemNotFound {
            return nil
        }
        guard status == errSecSuccess, let data = result as? Data else {
            throw CredentialStoreError(status: status)
        }
        return data
    }
}
