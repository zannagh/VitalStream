import CryptoKit
import Foundation

/// Group keys the phone adds to the account after its keys were made (context data): kept in the key file under RK
/// beside the others, so every later kit, recovery and move carries them (`ContextGroupsActivation`).
extension PhoneRootKeyStore {
    /// Keys for `wanted` groups the pin does not list yet, which the next change 0 adds (context data): sealed under RK and
    /// kept in the key file before anything is sent, so the keys of a manifest the phone signs are always on the phone.
    /// A key an earlier try made and never got listed (a seal above the group's last listed epoch) is taken again, so a
    /// retry sends the same key; otherwise a new key one epoch above the group's last one, or epoch 1. Their seals, in the
    /// order of `wanted`.
    func addGroupKeys(pin: PhoneManifestPin, opener: PhoneSlotSealer, groups wanted: [String]) throws -> [PhoneMoveSeal] {
        try SlotFiles.locked(folder, name(pin.userId)) {
            let file = try file(pin.userId)
            guard file.keyEpoch == pin.keyEpoch, !wanted.contains(where: { group in pin.listed.contains { $0.group == group } }) else {
                throw VS1Error.unacceptableKey
            }
            var seals = file.seals
            var added: [PhoneMoveSeal] = []
            var rootKey: SymmetricKey?
            for group in wanted {
                let floor = pin.groups.first { $0.group == group }?.groupEpoch ?? 0
                if let earlier = Self.unlisted(group, floor: floor, in: seals) {
                    added.append(earlier)
                    continue
                }
                let key = try rootKey ?? self.rootKey(of: file, userId: pin.userId, opener: opener)
                rootKey = key
                let privateKey = Curve25519.KeyAgreement.PrivateKey()
                let publicKey = privateKey.publicKey.rawRepresentation
                let context = try KeySealContext.key(
                    userId: pin.userId, keyEpoch: file.keyEpoch, target: group, groupEpoch: floor + 1, publicKey: publicKey)
                let sealed = try PhoneKeySeal.seal(privateKey.rawRepresentation, under: key, context: context)
                let seal = PhoneMoveSeal(target: group, groupEpoch: floor + 1, publicKey: publicKey, sealed: sealed)
                seals.append(seal)
                added.append(seal)
            }
            if seals.count != file.seals.count {
                let updated = PhoneKeyFile(keyEpoch: file.keyEpoch, sealedRootKey: file.sealedRootKey, seals: seals, ownKeys: file.ownKeys)
                try SlotFiles.write(try JSONEncoder().encode(updated), folder, name(pin.userId), exclusive: false)
            }
            return added
        }
    }

    /// The seals of keys `addGroupKeys` made for `wanted` groups that `pin` does not list yet; read without RK. Empty when
    /// there is no key file or it is of another key epoch.
    func unlistedGroupSeals(pin: PhoneManifestPin, groups wanted: [String]) throws -> [PhoneMoveSeal] {
        guard let data = try SlotFiles.read(folder.appendingPathComponent(name(pin.userId))) else {
            return []
        }
        let file = try JSONDecoder().decode(PhoneKeyFile.self, from: data)
        guard file.keyEpoch == pin.keyEpoch else {
            return []
        }
        return wanted.filter { group in !pin.listed.contains { $0.group == group } }.compactMap { group in
            Self.unlisted(group, floor: pin.groups.first { $0.group == group }?.groupEpoch ?? 0, in: file.seals)
        }
    }

    /// Whether this phone holds keys of the account: only a phone that set up, moved, recovered or took over the keys
    /// has a key file.
    static func holdsKeys(folder: URL, userId: UUID) -> Bool {
        FileManager.default.fileExists(atPath: folder.appendingPathComponent(fileName(userId)).path)
    }

    // A seal above the group's last listed epoch was made for adding the group and never listed.
    private static func unlisted(_ group: String, floor: Int64, in seals: [PhoneMoveSeal]) -> PhoneMoveSeal? {
        seals.last { $0.target == group && $0.groupEpoch > floor }
    }
}
