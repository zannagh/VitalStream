import CryptoKit
import Foundation

/// What the phone makes for a move (docs/phone-keys.md, §1 steps 4 to 6), or for a new account's first manifest (`genesis`), from the server's last manifest and the keys it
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
    /// The two groups of the recovery code (0 to 7, ascending) the owner must type back, drawn at random: 40 bits.
    let recoveryChallenge: [Int]

    static func make(userId: UUID, phoneId: UUID, oldSigned: Data, handoff: KeyHandoffKeys) throws -> PhoneMovePlan {
        let old = try SignedManifest(parsing: oldSigned).manifest
        guard old.userId == userId, handoff.identity.publicKey.rawRepresentation == old.identityKey else {
            throw VS1Error.unacceptableKey
        }
        return try make(
            userId: userId, phoneId: phoneId, previousHash: Data(SHA256.hash(data: oldSigned)),
            old: (old.keyEpoch, old.counter, old.groups), history: handoff.groups, change: .handover)
    }

    /// A new account's first manifest, at setup: a change 1 with key epoch 1 and counter 1 and no previous manifest, a
    /// first key (epoch 1) for every group but the context ones (listed once the owner turns context on), and no history.
    static func genesis(userId: UUID, phoneId: UUID) throws -> PhoneMovePlan {
        let groups = VS1TypeGroups.groups.subtracting(SyncEngine.contextGroups).sorted().map {
            ManifestGroupKey(group: $0, groupEpoch: 0, publicKey: Data())
        }
        return try make(
            userId: userId, phoneId: phoneId, previousHash: Data(), old: (0, 0, groups), history: [], change: .genesis)
    }

    /// A recovery's change 4 after the phone-signed `oldSigned`, whose keys the recovery code opened (`handoff`: the old
    /// identity key, and every group key of that epoch, history ones included).
    static func recovering(userId: UUID, phoneId: UUID, oldSigned: Data, handoff: KeyHandoffKeys) throws -> PhoneMovePlan {
        let old = try SignedPhoneManifest(parsing: oldSigned).manifest
        guard old.userId == userId, handoff.identity.publicKey.rawRepresentation == old.identityKey else {
            throw VS1Error.unacceptableKey
        }
        return try make(
            userId: userId, phoneId: phoneId, previousHash: Data(SHA256.hash(data: oldSigned)),
            old: (old.keyEpoch, old.counter, old.groups), history: handoff.groups, change: .rotationForCause)
    }

    /// A new kit on the phone itself: a change 4 after its confirmed `pin` (same phone), with the keys it holds (`handoff`:
    /// the identity key and every group key of that epoch, history ones included) sealed as history under the new RK.
    static func renewing(pin: PhoneManifestPin, handoff: KeyHandoffKeys) throws -> PhoneMovePlan {
        guard handoff.identity.publicKey.rawRepresentation == pin.identityKey else {
            throw VS1Error.unacceptableKey
        }
        return try make(
            userId: pin.userId, phoneId: pin.phone.phoneId, previousHash: pin.manifestHash,
            old: (pin.keyEpoch, pin.counter, pin.listed), history: handoff.groups, change: .rotationForCause)
    }

    /// A move between phones: a change 3 after the phone-signed `oldSigned` (its `pin`), naming the new phone with the
    /// upload key its QR code showed, with the old keys the recovery code opened (`handoff`) sealed as history.
    static func movingTo(
        phoneId: UUID, upload: Curve25519.Signing.PrivateKey, pin: PhoneManifestPin, oldSigned: Data, handoff: KeyHandoffKeys
    ) throws -> PhoneMovePlan {
        guard handoff.identity.publicKey.rawRepresentation == pin.identityKey else {
            throw VS1Error.unacceptableKey
        }
        return try make(
            userId: pin.userId, phoneId: phoneId, previousHash: Data(SHA256.hash(data: oldSigned)),
            old: (pin.keyEpoch, pin.counter, pin.listed), history: handoff.groups, change: .rotation, upload: upload)
    }

    private static func make(
        userId: UUID, phoneId: UUID, previousHash: Data, old: (keyEpoch: Int64, counter: Int64, groups: [ManifestGroupKey]),
        history: [HandoffGroupKey], change: KeyChangeKind, upload: Curve25519.Signing.PrivateKey = .init()
    ) throws -> PhoneMovePlan {
        let keys = try PhoneMoveKeys.make(groups: old.groups, upload: upload)
        let keyEpoch = old.keyEpoch + 1
        let manifest = PhoneManifest(
            userId: userId, keyEpoch: keyEpoch, counter: old.counter + 1, signedAtMs: 1,
            previousHash: previousHash, change: change,
            identityKey: keys.identity.publicKey.rawRepresentation, signingPhoneId: phoneId,
            phones: [ManifestPhone(
                phoneId: phoneId, sealingKey: keys.sealing.publicKey.rawRepresentation,
                uploadKey: keys.upload.publicKey.rawRepresentation)],
            groups: keys.groups.map {
                ManifestGroupKey(group: $0.group, groupEpoch: $0.groupEpoch, publicKey: $0.privateKey.publicKey.rawRepresentation)
            },
            grants: [])
        let seals = try sealed(userId, keyEpoch, keys, history: history)
        let recovery = try recovery(userId, keyEpoch, keys)
        let challenge = Array((0..<recoveryGroups).shuffled().prefix(2)).sorted()
        return PhoneMovePlan(
            userId: userId, keys: keys, manifest: manifest, seals: seals, recovery: recovery, recoveryChallenge: challenge)
    }

    /// Whether the owner typed back exactly the groups of `recoveryChallenge` (index to text, case and spaces ignored), and
    /// the recovery seal opens to the root key.
    func confirmsRecovery(_ answers: [Int: String]) -> Bool {
        let groups = keys.recoveryCode.formatted().split(separator: "-").map(String.init)
        let typedAll = Set(answers.keys) == Set(recoveryChallenge) && answers.allSatisfy { index, typed in
            groups.indices.contains(index) && typed.trimmingCharacters(in: .whitespaces).uppercased() == groups[index]
        }
        guard typedAll,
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

    private static let recoveryGroups = 8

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
