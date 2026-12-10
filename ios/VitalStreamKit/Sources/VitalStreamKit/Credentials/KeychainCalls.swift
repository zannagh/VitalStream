import Foundation
import Security

/// The four Keychain calls the credential store makes, behind a seam so its steps can be tested with a fake Keychain.
protocol KeychainCalls: Sendable {
    func add(_ attributes: [String: Any]) -> OSStatus
    /// The status, and the item's data when it was found.
    func copyData(_ query: [String: Any]) -> (OSStatus, Data?)
    func update(_ query: [String: Any], to changes: [String: Any]) -> OSStatus
    func delete(_ query: [String: Any]) -> OSStatus
}
