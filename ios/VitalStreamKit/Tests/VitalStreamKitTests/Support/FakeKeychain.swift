import Foundation
import Security
@testable import VitalStreamKit

/// A Keychain in memory, keyed by account, that can be told to fail one kind of call on one account.
final class FakeKeychain: KeychainCalls, @unchecked Sendable {
    enum Call: Hashable {
        case add(String), update(String), delete(String), copy(String)
    }

    private let items = Locked<[String: Data]>([:])
    private let failures = Locked<[Call: OSStatus]>([:])
    private let accessible = Locked<[String: String]>([:])

    var accounts: [String: Data] { items.withLock { $0 } }

    func fail(_ call: Call, with status: OSStatus = errSecIO) {
        failures.withLock { $0[call] = status }
    }

    func heal() {
        failures.withLock { $0 = [:] }
    }

    func accessClass(of account: String) -> String? {
        accessible.withLock { $0[account] }
    }

    func add(_ attributes: [String: Any]) -> OSStatus {
        let account = Self.account(attributes)
        // As the Keychain does: a duplicate is reported before anything else can fail.
        if items.withLock({ $0[account] != nil }) {
            return errSecDuplicateItem
        }
        if let status = failure(.add(account)) {
            return status
        }
        return items.withLock { items in
            guard items[account] == nil else {
                return errSecDuplicateItem
            }
            items[account] = attributes[kSecValueData as String] as? Data
            accessible.withLock { $0[account] = attributes[kSecAttrAccessible as String] as? String }
            return errSecSuccess
        }
    }

    func copyData(_ query: [String: Any]) -> (OSStatus, Data?) {
        let account = Self.account(query)
        if let status = failure(.copy(account)) {
            return (status, nil)
        }
        return items.withLock { $0[account] }.map { (errSecSuccess, $0) } ?? (errSecItemNotFound, nil)
    }

    func update(_ query: [String: Any], to changes: [String: Any]) -> OSStatus {
        let account = Self.account(query)
        if let status = failure(.update(account)) {
            return status
        }
        guard let renamed = changes[kSecAttrAccount as String] as? String else {
            return errSecParam
        }
        return items.withLock { items in
            guard let value = items.removeValue(forKey: account) else {
                return errSecItemNotFound
            }
            items[renamed] = value
            return errSecSuccess
        }
    }

    func delete(_ query: [String: Any]) -> OSStatus {
        let account = Self.account(query)
        if let status = failure(.delete(account)) {
            return status
        }
        return items.withLock { $0.removeValue(forKey: account) } == nil ? errSecItemNotFound : errSecSuccess
    }

    private func failure(_ call: Call) -> OSStatus? {
        failures.withLock { $0[call] }
    }

    private static func account(_ query: [String: Any]) -> String {
        query[kSecAttrAccount as String] as? String ?? ""
    }
}
