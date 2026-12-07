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

    static func make(groups old: [ManifestGroupKey]) throws -> PhoneMoveKeys {
        PhoneMoveKeys(
            rootKey: SymmetricKey(size: .bits256),
            identity: Curve25519.Signing.PrivateKey(),
            sealing: Curve25519.KeyAgreement.PrivateKey(),
            upload: Curve25519.Signing.PrivateKey(),
            groups: old.map { HandoffGroupKey(group: $0.group, groupEpoch: $0.groupEpoch + 1, privateKey: .init()) },
            recoveryCode: try RecoveryCode(bytes: Data((0..<RecoveryCode.size).map { _ in UInt8.random(in: .min ... .max) })),
            recoveryId: UUID())
    }
}
