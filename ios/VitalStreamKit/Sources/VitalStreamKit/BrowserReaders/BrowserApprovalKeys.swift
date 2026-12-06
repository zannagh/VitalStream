import CryptoKit
import Foundation

/// What approving a browser needs from the phone's keys: its own account (from its pin, never from a QR), the newest
/// manifest's key epoch and groups (what the approval screen offers), the group keys and the identity key. The phone
/// holds these once the account moved to phone keys; until then nothing provides them, and nothing can be approved.
public protocol BrowserApprovalKeys: Sendable {
    var accountId: UUID { get }
    var keyEpoch: Int64 { get }
    /// The groups and their public keys as the newest accepted manifest lists them.
    var listed: [ManifestGroupKey] { get }
    func groupKey(_ group: String, epoch: Int64) throws -> Curve25519.KeyAgreement.PrivateKey
    func identityKey() throws -> Curve25519.Signing.PrivateKey
}
