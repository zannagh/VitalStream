import CryptoKit
import Foundation

/// What the phone makes for a move (docs/phone-keys.md, §1 steps 4 to 6), from the server's last manifest and the keys it
/// handed over, which the test read checked: new keys, the change 2 (not signed yet: `PhoneManifestSigner` signs it on a
/// slot whose base is the server's last manifest, with the old identity key's `key-change`), the identity key and every
/// new group key sealed under the new root key, every old group key sealed under it as a history key, and the root key
/// sealed under the recovery code with the code's verifier.
struct PhoneMovePlan: Sendable {
    let userId: UUID
    let keys: PhoneMoveKeys
    let manifest: PhoneManifest
    let seals: [PhoneMoveSeal]
    let recovery: PhoneMoveRecovery

    static func make(userId: UUID, phoneId: UUID, oldSigned: Data, handoff: KeyHandoffKeys) throws -> PhoneMovePlan {
        let old = try SignedManifest(parsing: oldSigned).manifest
        guard old.userId == userId, handoff.identity.publicKey.rawRepresentation == old.identityKey else {
            throw VS1Error.unacceptableKey
        }
        let keys = try PhoneMoveKeys.make(groups: old.groups)
        let keyEpoch = old.keyEpoch + 1
        let manifest = PhoneManifest(
            userId: userId, keyEpoch: keyEpoch, counter: old.counter + 1, signedAtMs: 1,
            previousHash: Data(SHA256.hash(data: oldSigned)), change: .handover,
            identityKey: keys.identity.publicKey.rawRepresentation, signingPhoneId: phoneId,
            phones: [ManifestPhone(
                phoneId: phoneId, sealingKey: keys.sealing.publicKey.rawRepresentation,
                uploadKey: keys.upload.publicKey.rawRepresentation)],
            groups: keys.groups.map {
                ManifestGroupKey(group: $0.group, groupEpoch: $0.groupEpoch, publicKey: $0.privateKey.publicKey.rawRepresentation)
            },
            grants: [])
        let seals = try sealed(userId, keyEpoch, keys, history: handoff.groups)
        let recovery = try recovery(userId, keyEpoch, keys)
        return PhoneMovePlan(userId: userId, keys: keys, manifest: manifest, seals: seals, recovery: recovery)
    }

    /// Whether the owner typed the recovery code's last group (ignoring case), and the recovery seal opens to the root key.
    func confirmsRecovery(lastGroup typed: String) -> Bool {
        let shown = keys.recoveryCode.formatted().split(separator: "-").last.map(String.init) ?? ""
        guard !shown.isEmpty, typed.trimmingCharacters(in: .whitespaces).uppercased() == shown,
              let context = try? KeySealContext.recovery(
                  userId: userId, recoveryId: keys.recoveryId, keyEpoch: manifest.keyEpoch, identityKey: manifest.identityKey),
              let opened = try? PhoneKeySeal.open(recovery.sealed, under: keys.recoveryCode.key, context: context)
        else {
            return false
        }
        return keys.rootKey.withUnsafeBytes { ConstantTime.equals(Data($0), opened) }
    }

    /// The upload for `POST /sync/v1/phone-move/complete`, with the change 2 as the signer returned it.
    func completion(moveId: UUID, signed: Data) -> PhoneMoveCompletion {
        PhoneMoveCompletion(moveId: moveId, manifest: signed, seals: seals, recovery: recovery)
    }

    private static func sealed(
        _ userId: UUID, _ keyEpoch: Int64, _ keys: PhoneMoveKeys, history: [HandoffGroupKey]
    ) throws -> [PhoneMoveSeal] {
        let identity = keys.identity
        var seals = [
            try seal(
                userId, keyEpoch, keys.rootKey, "identity", 0, identity.rawRepresentation,
                identity.publicKey.rawRepresentation),
        ]
        for group in keys.groups + history {
            seals.append(try seal(
                userId, keyEpoch, keys.rootKey, group.group, group.groupEpoch, group.privateKey.rawRepresentation,
                group.privateKey.publicKey.rawRepresentation))
        }
        return seals
    }

    private static func seal(
        _ userId: UUID, _ keyEpoch: Int64, _ rootKey: SymmetricKey, _ target: String, _ groupEpoch: Int64, _ privateKey: Data,
        _ publicKey: Data
    ) throws -> PhoneMoveSeal {
        let context = try KeySealContext.key(
            userId: userId, keyEpoch: keyEpoch, target: target, groupEpoch: groupEpoch, publicKey: publicKey)
        let sealed = try PhoneKeySeal.seal(privateKey, under: rootKey, context: context)
        return PhoneMoveSeal(target: target, groupEpoch: groupEpoch, publicKey: publicKey, sealed: sealed)
    }

    private static func recovery(_ userId: UUID, _ keyEpoch: Int64, _ keys: PhoneMoveKeys) throws -> PhoneMoveRecovery {
        let context = try KeySealContext.recovery(
            userId: userId, recoveryId: keys.recoveryId, keyEpoch: keyEpoch,
            identityKey: keys.identity.publicKey.rawRepresentation)
        let rootKey = keys.rootKey.withUnsafeBytes { Data($0) }
        let code = keys.recoveryCode.key.withUnsafeBytes { Data($0) }
        return PhoneMoveRecovery(
            recoveryId: keys.recoveryId,
            sealed: try PhoneKeySeal.seal(rootKey, under: keys.recoveryCode.key, context: context),
            verifier: try RecoveryVerifier.derive(code: code, userId: userId, recoveryId: keys.recoveryId))
    }
}
