import Foundation
import Security

extension KeychainCredentialStore {
    /// Replaces the slot's stored value with `value`, in three steps that each leave one readable value:
    /// 1. store `value` under the staging account (the old value is still there);
    /// 2. delete the old value (`read` now finds the staged one);
    /// 3. move the staged item to the slot's own account.
    /// If step 3 fails, `value` is stored again under the slot's account and the staged item removed.
    func swap(in value: Data, for slot: CredentialSlot) throws {
        try remove(slot.stagingAccount)
        let staged = calls.add(item(slot.stagingAccount, value: value))
        guard staged == errSecSuccess else {
            throw CredentialStoreError(status: staged)
        }
        do {
            try remove(slot.account)
        } catch {
            // The old value is still in place; the staged one must not outlive this failure.
            try? remove(slot.stagingAccount)
            throw error
        }
        guard calls.update(match(slot.stagingAccount), to: [kSecAttrAccount as String: slot.account]) != errSecSuccess else {
            return
        }
        let added = calls.add(item(slot.account, value: value))
        guard added == errSecSuccess else {
            // The staged item still holds the value and is what `read` returns.
            throw CredentialStoreError(status: added)
        }
        try remove(slot.stagingAccount)
    }
}
