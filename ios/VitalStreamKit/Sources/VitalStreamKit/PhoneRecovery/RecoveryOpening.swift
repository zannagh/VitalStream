import CryptoKit
import Foundation

/// Opens a recovery on the recovering phone. The code opens RK only under a context naming the account, the recovery id,
/// the key epoch and the identity key, so a server that swaps any of them fails here. The manifest must then pass as at
/// first use (that identity key, at least the kit's minimums), and every key RK opens must be the one its seal names.
enum RecoveryOpening {
    static let identityTarget = "identity"

    static func open(
        _ answer: RecoverySealAnswer, code: RecoveryCode, userId: UUID, minKeyEpoch: Int64, minCounter: Int64, now: Date
    ) throws -> RecoveryOpened {
        let head = try SignedPhoneManifest(parsing: answer.manifest).manifest
        guard head.userId == userId, head.keyEpoch == answer.keyEpoch, head.identityKey == answer.identityPublicKey else {
            throw PhoneRecoveryRefusal.notTheAccountsSeal
        }
        let context = try KeySealContext.recovery(
            userId: userId, recoveryId: answer.recoveryId, keyEpoch: head.keyEpoch, identityKey: head.identityKey)
        guard var opened = try? PhoneKeySeal.open(answer.sealed, under: code.key, context: context) else {
            throw PhoneRecoveryRefusal.wrongCode
        }
        let rootKey = SymmetricKey(data: opened)
        opened.resetBytes(in: 0..<opened.count)
        let firstUse = PhoneManifestFirstUse(
            userId: userId, identityFingerprint: try Fingerprint.of(head.identityKey, role: .phoneIdentity),
            minKeyEpoch: minKeyEpoch, minCounter: minCounter)
        guard let pin = try PhoneManifestVerifier.verifyFirstUse(answer.manifest, firstUse, now: now).pin else {
            throw PhoneRecoveryRefusal.notTheAccountsSeal
        }
        return RecoveryOpened(
            signed: answer.manifest, pin: pin, recoveryId: answer.recoveryId,
            keys: try keys(answer.seals, rootKey, head))
    }

    private static func keys(_ seals: [PhoneMoveSeal], _ rootKey: SymmetricKey, _ head: PhoneManifest) throws -> KeyHandoffKeys {
        var identity: Curve25519.Signing.PrivateKey?
        var groups: [HandoffGroupKey] = []
        for seal in seals {
            let context = try KeySealContext.key(
                userId: head.userId, keyEpoch: head.keyEpoch, target: seal.target, groupEpoch: seal.groupEpoch,
                publicKey: seal.publicKey)
            guard let raw = try? PhoneKeySeal.open(seal.sealed, under: rootKey, context: context) else {
                throw PhoneRecoveryRefusal.keysDoNotFit
            }
            if seal.target == identityTarget {
                let key = try Curve25519.Signing.PrivateKey(rawRepresentation: raw)
                guard seal.groupEpoch == 0, key.publicKey.rawRepresentation == head.identityKey else {
                    throw PhoneRecoveryRefusal.keysDoNotFit
                }
                identity = key
            } else {
                let key = try Curve25519.KeyAgreement.PrivateKey(rawRepresentation: raw)
                guard key.publicKey.rawRepresentation == seal.publicKey else {
                    throw PhoneRecoveryRefusal.keysDoNotFit
                }
                groups.append(HandoffGroupKey(group: seal.target, groupEpoch: seal.groupEpoch, privateKey: key))
            }
        }
        let complete = head.groups.allSatisfy { named in
            groups.contains {
                $0.group == named.group && $0.groupEpoch == named.groupEpoch
                    && $0.privateKey.publicKey.rawRepresentation == named.publicKey
            }
        }
        guard let identity, complete else {
            throw PhoneRecoveryRefusal.keysDoNotFit
        }
        return KeyHandoffKeys(identity: identity, groups: groups)
    }
}
