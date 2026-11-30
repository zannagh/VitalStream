import Foundation
import Security

extension KeychainCredentialStore {
    /// Swaps an existing item for `item` without a moment where the value is gone. The new item is stored under a
    /// scratch account first; only then does the old one go, and the scratch item takes its account. A failure before
    /// the old item is deleted leaves it untouched.
    func replace(_ item: [String: Any], in slot: CredentialSlot) throws {
        let scratch = scratchAccount(slot)
        var added = item
        added[kSecAttrAccount as String] = scratch
        try delete(account: scratch)
        let status = SecItemAdd(added as CFDictionary, nil)
        guard status == errSecSuccess else {
            throw CredentialStoreError(status: status)
        }
        do {
            try delete(account: slot.rawValue)
        } catch {
            try? delete(account: scratch)
            throw error
        }
        let renamed = SecItemUpdate(
            query(account: scratch) as CFDictionary,
            [kSecAttrAccount as String: slot.rawValue] as CFDictionary
        )
        if renamed != errSecSuccess {
            // The old item is gone: put the value back under its own account; until then the scratch item is read.
            let restored = SecItemAdd(item as CFDictionary, nil)
            guard restored == errSecSuccess else {
                throw CredentialStoreError(status: restored)
            }
            try delete(account: scratch)
        }
    }
}
