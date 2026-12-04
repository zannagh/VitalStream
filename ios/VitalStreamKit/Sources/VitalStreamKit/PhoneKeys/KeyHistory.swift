import CryptoKit
import Foundation

/// What an account's manifests have listed so far: the phone, the newest key of each group and the hash of every public
/// key ever seen. A key that was replaced or left out never comes back, in any role.
struct KeyHistory {
    let phone: ManifestPhone?
    let groups: [GroupKeyMark]
    let usedKeys: Set<Data>

    static let empty = KeyHistory(phone: nil, groups: [], usedKeys: [])

    private init(phone: ManifestPhone?, groups: [GroupKeyMark], usedKeys: Set<Data>) {
        self.phone = phone
        self.groups = groups
        self.usedKeys = usedKeys
    }

    init(of pin: PhoneManifestPin) {
        self.init(phone: pin.phone, groups: pin.groups, usedKeys: pin.usedKeys)
    }

    /// What the last manifest in the server-key format tells.
    init(of old: KeyManifest) {
        var keys = [old.identityKey, old.queueSigningKey] + old.groups.map(\.publicKey)
        if let previous = old.previousIdentityKey {
            keys.append(previous)
        }
        self.init(phone: nil, groups: old.groups.map { group in
            GroupKeyMark(group: group.group, groupEpoch: group.groupEpoch, publicKey: group.publicKey, keyEpoch: old.keyEpoch)
        }, usedKeys: Set(keys.map(Self.hash)))
    }

    /// Checks the manifest's keys against this history and returns the history with them added.
    func advance(with manifest: PhoneManifest) throws -> KeyHistory {
        try checkPhone(manifest)
        var marks: [String: GroupKeyMark] = [:]
        for mark in groups {
            marks[mark.group] = mark
        }
        for group in manifest.groups {
            try check(group, against: marks[group.group], keyEpoch: manifest.keyEpoch)
            marks[group.group] = GroupKeyMark(group: group.group, groupEpoch: group.groupEpoch,
                                              publicKey: group.publicKey, keyEpoch: manifest.keyEpoch)
        }
        return KeyHistory(
            phone: manifest.phones[0],
            groups: marks.values.sorted { $0.group.utf8.lexicographicallyPrecedes($1.group.utf8) },
            usedKeys: usedKeys.union(Self.keys(of: manifest).map(Self.hash))
        )
    }

    private static func keys(of manifest: PhoneManifest) -> [Data] {
        let phone = manifest.phones[0]
        let keys = manifest.groups.map(\.publicKey) + [manifest.identityKey, phone.sealingKey, phone.uploadKey]
        return manifest.changesIdentity ? keys + [manifest.previousIdentityKey] : keys
    }

    private static func hash(_ key: Data) -> Data {
        Data(SHA256.hash(data: key))
    }

    private func checkPhone(_ manifest: PhoneManifest) throws {
        let listed = manifest.phones[0]
        if let phone, !manifest.changesIdentity {
            guard listed == phone else {
                throw PhoneManifestRefusal.phoneChanged
            }
            return
        }
        try requireUnused(manifest.identityKey)
        try requireUnused(listed.sealingKey)
        try requireUnused(listed.uploadKey)
    }

    /// A group keeps its key only within one key epoch; otherwise it needs a higher epoch and an unused key.
    private func check(_ listed: ManifestGroupKey, against mark: GroupKeyMark?, keyEpoch: Int64) throws {
        if let mark {
            if mark.keyEpoch == keyEpoch, mark.groupEpoch == listed.groupEpoch, mark.publicKey == listed.publicKey {
                return
            }
            guard listed.groupEpoch > mark.groupEpoch else {
                throw PhoneManifestRefusal.groupRollback
            }
        }
        try requireUnused(listed.publicKey)
    }

    private func requireUnused(_ key: Data) throws {
        guard !usedKeys.contains(Self.hash(key)) else {
            throw PhoneManifestRefusal.keyReuse
        }
    }
}
