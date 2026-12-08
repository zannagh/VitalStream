import CryptoKit
import Foundation

/// The keys a move makes on the phone: a new root key, identity key, the phone's own sealing and upload keys, a new key
/// for every group, and the recovery code. Held in memory only; the app locks the root key to the Secure Enclave.
struct PhoneMoveKeys: Sendable {
    let rootKey: SymmetricKey
    let identity: Curve25519.Signing.PrivateKey
    let sealing: Curve25519.KeyAgreement.PrivateKey
    let upload: Curve25519.Signing.PrivateKey
    let groups: [HandoffGroupKey]
    let recoveryCode: RecoveryCode
    let recoveryId: UUID

    /// `upload` is given at a move between phones: the one the new phone's QR code showed.
    static func make(groups old: [ManifestGroupKey], upload: Curve25519.Signing.PrivateKey = .init()) throws -> PhoneMoveKeys {
        PhoneMoveKeys(
            rootKey: SymmetricKey(size: .bits256),
            identity: Curve25519.Signing.PrivateKey(),
            sealing: Curve25519.KeyAgreement.PrivateKey(),
            upload: upload,
            groups: old.map { HandoffGroupKey(group: $0.group, groupEpoch: $0.groupEpoch + 1, privateKey: .init()) },
            recoveryCode: RecoveryCode.generate(),
            recoveryId: UUID())
    }
}
